using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

internal sealed class ManualTimeProvider : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Hasher real, com um gancho entre a leitura do usuário e a gravação.</summary>
internal sealed class HookedPasswordHasher : IPasswordHasher
{
    private static readonly IdentityPasswordHasher Real = new();
    private int _verifications;

    public int Verifications => _verifications;

    public Action<int>? OnVerify { get; set; }

    public string Hash(string password) => Real.Hash(password);

    public bool Verify(string? passwordHash, string password)
    {
        var result = Real.Verify(passwordHash, password);
        var count = Interlocked.Increment(ref _verifications);
        OnVerify?.Invoke(count);
        return result;
    }
}

internal sealed class AuthenticationHarness
{
    public const string Password = "senha-correta-123";

    private readonly PostgreSqlFixture _database;

    public AuthenticationHarness(PostgreSqlFixture database, params IInterceptor[] interceptors)
    {
        _database = database;
        var builder = new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(database.ConnectionString);
        builder.AddInterceptors(interceptors);
        Service = new AuthenticationService(
            new AuthenticationStoreFactory(builder.Options), Hasher, Time, new AuthenticationOptions());
    }

    public OfficeId OfficeId { get; } = OfficeId.New();

    public ManualTimeProvider Time { get; } = new();

    public HookedPasswordHasher Hasher { get; } = new();

    public AuthenticationService Service { get; }

    public async Task<User> AddUserAsync(bool withPassword = true, bool mustChange = false)
    {
        var user = User.Create(
            OfficeId, $"u{Guid.NewGuid():N}", "Auth", await _database.AddRoleAsync(OfficeId), CompanyScope.All()).Value;
        if (withPassword)
        {
            var hash = Hasher.Hash(Password);
            _ = mustChange ? user.SetInitialPassword(hash) : user.ChangePassword(hash);
        }

        await using var context = Context();
        context.Add(user);
        await context.SaveChangesAsync();
        return user;
    }

    public Task<Result<LoginOutcome>> LoginAsync(UserId userId, string password = Password) =>
        Service.LoginAsync(OfficeId, userId, password, Guid.NewGuid(), CancellationToken.None);

    public Task<Result<SessionTokens>> RefreshAsync(string token) =>
        Service.RefreshAsync(token, Guid.NewGuid(), CancellationToken.None);

    public Task<Result> LogoutAsync(string token) =>
        Service.LogoutAsync(token, Guid.NewGuid(), CancellationToken.None);

    public Task<Result> ChangePasswordAsync(UserId userId, string newPassword, string current = Password) =>
        Service.ChangePasswordAsync(OfficeId, userId, current, newPassword, Guid.NewGuid(), CancellationToken.None);

    public IdentityDbContext Context() => _database.CreateContext(new TestTenantContext(OfficeId));

    public async Task ChangeUserAsync(UserId id, Action<User> change)
    {
        await using var context = Context();
        change(await context.Set<User>().SingleAsync(user => user.Id == id));
        await context.SaveChangesAsync();
    }

    public async Task<User> UserAsync(UserId id)
    {
        await using var context = Context();
        return await context.Set<User>().SingleAsync(user => user.Id == id);
    }

    public async Task<List<Session>> SessionsAsync()
    {
        await using var context = Context();
        return await context.Set<Session>().OrderBy(session => session.CreatedAt).ToListAsync();
    }

    public async Task<List<AccessEvent>> EventsAsync()
    {
        await using var context = Context();
        return await context.Set<AccessEvent>().OrderBy(access => access.Id).ToListAsync();
    }

    /// <summary>Todas as linhas de todas as tabelas do módulo, como texto.</summary>
    public async Task<string> DumpDatabaseAsync()
    {
        await using var connection = new NpgsqlConnection(_database.ConnectionString);
        await connection.OpenAsync();
        var dump = new System.Text.StringBuilder();
        foreach (var table in new[] { "users", "sessions", "refresh_tokens", "access_events" })
        {
            await using var command = new NpgsqlCommand($"SELECT row_to_json(t)::text FROM identity.{table} t", connection);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                dump.AppendLine(reader.GetString(0));
            }
        }

        return dump.ToString();
    }
}

internal sealed class FailingSaveInterceptor : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("banco indisponível");
}

internal sealed class AlwaysConflictingSaveInterceptor : SaveChangesInterceptor
{
    public int Attempts { get; private set; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Attempts++;
        throw new DbUpdateConcurrencyException("conflito forçado");
    }
}

/// <summary>Falha a gravação ou segura as gravações até todas terem lido, quando armado.</summary>
internal sealed class SwitchableSaveInterceptor : SaveChangesInterceptor
{
    private readonly TaskCompletionSource _allArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _expected;
    private int _arrived;

    public bool Fail { get; set; }

    /// <summary>Roda uma vez, entre a leitura e a gravação.</summary>
    public Func<Task>? BeforeNextSave { get; set; }

    public Action? OnConflict { get; set; }

    public override ValueTask<InterceptionResult> ThrowingConcurrencyExceptionAsync(
        ConcurrencyExceptionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        OnConflict?.Invoke();
        return ValueTask.FromResult(result);
    }

    public void HoldUntil(int saves) => _expected = saves;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Fail)
        {
            throw new InvalidOperationException("banco indisponível");
        }

        if (BeforeNextSave is { } action)
        {
            BeforeNextSave = null;
            await action();
        }

        if (_expected > 0)
        {
            if (Interlocked.Increment(ref _arrived) == _expected)
            {
                _allArrived.SetResult();
            }

            await _allArrived.Task.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);
        }

        return result;
    }
}

/// <summary>Roda uma ação logo depois que o refresh token é lido, antes da leitura da sessão.</summary>
internal sealed class AfterTokenReadInterceptor : DbCommandInterceptor
{
    public Func<Task>? Next { get; set; }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (Next is { } action && command.CommandText.Contains("FROM identity.refresh_tokens", StringComparison.Ordinal))
        {
            Next = null;
            await action();
        }

        return result;
    }
}

/// <summary>Roda uma ação depois de cada leitura de sessão, entre ela e a gravação.</summary>
internal sealed class AfterSessionReadInterceptor : DbCommandInterceptor
{
    private bool _running;

    public Func<Task>? Always { get; set; }

    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (Always is { } action && !_running
            && command.CommandText.Contains("FROM identity.sessions", StringComparison.Ordinal))
        {
            _running = true;
            try
            {
                await action();
            }
            finally
            {
                _running = false;
            }
        }

        return result;
    }
}

internal sealed class FailingSessionUpdateInterceptor : DbCommandInterceptor
{
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default) =>
        command.CommandText.Contains("UPDATE identity.sessions", StringComparison.Ordinal)
            ? throw new InvalidOperationException("banco indisponível")
            : ValueTask.FromResult(result);
}
