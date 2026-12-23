using Microsoft.EntityFrameworkCore;
using Npgsql;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

[Collection(PostgreSqlFixtureGroup.Name)]
public sealed class SetupTests(PostgreSqlFixture database)
{
    private const string Password = "senha-do-master-1";
    private const string NewPassword = "senha-recuperada-2";

    [Fact]
    public async Task CreatesOfficeMasterRoleAndMasterUser()
    {
        var app = await NewInstallationAsync();

        Assert.False(await app.Setup.IsSetUpAsync(CancellationToken.None));
        var result = await app.SetUpAsync();

        Assert.True(result.IsSuccess);
        Assert.True(await app.Setup.IsSetUpAsync(CancellationToken.None));
        await using var context = app.Context(result.Value.OfficeId);
        var office = await context.Set<Office>().SingleAsync();
        var role = await context.Set<Role>().SingleAsync();
        var user = await context.Set<User>().SingleAsync();
        Assert.Equal(result.Value.OfficeId, office.Id);
        Assert.Equal(role.Id, office.MasterRoleId);
        Assert.Equal(user.Id, office.MasterUserId);
        Assert.False(role.IsSystem);
        Assert.Equal(PermissionCatalog.All, role.Permissions);
        Assert.False(user.MustChangePassword);
        Assert.True(user.CompanyScope.IncludesAll);
        Assert.Equal(
            [AccessEventType.OfficeSetUp, AccessEventType.RecoveryCodeIssued],
            (await context.Set<AccessEvent>().OrderBy(access => access.Id).ToListAsync()).Select(access => access.Type));
    }

    [Fact]
    public async Task StoresOnlyTheHashOfTheRecoveryCodeAndThePassword()
    {
        var app = await NewInstallationAsync();
        var outcome = (await app.SetUpAsync()).Value;

        var dump = await app.DumpAsync();

        Assert.DoesNotContain(outcome.RecoveryCode, dump, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(outcome.RecoveryCode.Replace("-", string.Empty), dump, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Password, dump, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunsOnlyOnce()
    {
        var app = await NewInstallationAsync();
        await app.SetUpAsync();

        var second = await app.SetUpAsync("outro");

        Assert.Equal("setup.already_done", second.Error.Code);
    }

    [Fact]
    public async Task ConcurrentSetupsCreateExactlyOneOffice()
    {
        var app = await NewInstallationAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(index => Task.Run(() => app.SetUpAsync($"master{index}"))));

        Assert.Single(results, result => result.IsSuccess);
        Assert.All(results.Where(result => result.IsFailure), result => Assert.Equal("setup.already_done", result.Error.Code));
        Assert.Equal(1, await app.CountAsync("offices"));
        Assert.Equal(1, await app.CountAsync("users"));
        Assert.Equal(1, await app.CountAsync("roles"));
    }

    [Fact]
    public async Task DatabaseRefusesASecondOffice()
    {
        var app = await NewInstallationAsync();
        await app.SetUpAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(() => app.ExecuteAsync(
            """
            INSERT INTO identity.roles (id, office_id, name, is_system, permissions)
            VALUES ('11111111-1111-1111-1111-111111111111', '22222222-2222-2222-2222-222222222222', 'x', false, '{}');
            INSERT INTO identity.users (id, office_id, user_name, display_name, role_id, status, must_change_password,
                failed_login_count, company_scope_all, company_ids)
            VALUES ('33333333-3333-3333-3333-333333333333', '22222222-2222-2222-2222-222222222222', 'x', 'x',
                '11111111-1111-1111-1111-111111111111', 'Active', false, 0, true, '{}');
            INSERT INTO identity.offices (id, created_at, master_user_id, master_role_id, recovery_code_hash)
            VALUES ('22222222-2222-2222-2222-222222222222', now(), '33333333-3333-3333-3333-333333333333',
                '11111111-1111-1111-1111-111111111111', 'x');
            """));

        Assert.Equal("ux_offices_single_row", exception.ConstraintName);
    }

    [Theory]
    [InlineData("master", "Master", "curta", "auth.password_too_short")]
    [InlineData("ab", "Master", Password, "user.user_name.invalid")]
    [InlineData("master", " ", Password, "user.display_name.empty")]
    public async Task InvalidDataCreatesNothing(string userName, string displayName, string password, string code)
    {
        var app = await NewInstallationAsync();

        var result = await app.Setup.SetUpAsync(userName, displayName, password, Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(code, result.Error.Code);
        Assert.False(await app.Setup.IsSetUpAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RecoveryResetsThePasswordRevokesSessionsAndReplacesTheCode()
    {
        var app = await NewInstallationAsync();
        var setup = (await app.SetUpAsync()).Value;
        var tokens = (await app.LoginAsync(setup, Password)).Value.Tokens!;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await app.LoginAsync(setup, "senha-errada-123");
        }

        // Aceita o código digitado em minúsculas e sem hífens.
        var recovered = await app.RecoverAsync(setup.RecoveryCode.Replace("-", string.Empty).ToLowerInvariant());

        Assert.True(recovered.IsSuccess);
        Assert.Equal("master", recovered.Value.UserName);
        Assert.NotEqual(setup.RecoveryCode, recovered.Value.NewRecoveryCode);
        Assert.True((await app.RefreshAsync(tokens.RefreshToken)).IsFailure);
        Assert.True((await app.LoginAsync(setup, NewPassword)).IsSuccess);
        Assert.True((await app.RecoverAsync(setup.RecoveryCode)).IsFailure);
        Assert.True((await app.RecoverAsync(recovered.Value.NewRecoveryCode)).IsSuccess);
    }

    [Fact]
    public async Task WrongRecoveryCodeChangesNothingAndIsAudited()
    {
        var app = await NewInstallationAsync();
        var setup = (await app.SetUpAsync()).Value;

        var result = await app.RecoverAsync("AAAA-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA-AAAA");

        Assert.Equal("recovery.denied", result.Error.Code);
        Assert.True((await app.LoginAsync(setup, Password)).IsSuccess);
        await using var context = app.Context(setup.OfficeId);
        Assert.True(await context.Set<AccessEvent>().AnyAsync(access => access.Type == AccessEventType.PasswordRecoveryFailed));
    }

    [Fact]
    public async Task RecoveryWithoutOfficeIsDenied()
    {
        var app = await NewInstallationAsync();

        Assert.Equal("recovery.denied", (await app.RecoverAsync("qualquer")).Error.Code);
    }

    [Fact]
    public async Task AccessReadsPermissionsAndDeniesARevokedSession()
    {
        var app = await NewInstallationAsync();
        var setup = (await app.SetUpAsync()).Value;
        var tokens = (await app.LoginAsync(setup, Password)).Value.Tokens!;
        // Mesmo que o conjunto gravado fique para trás do catálogo, o MASTER continua com tudo.
        await app.ExecuteAsync("UPDATE identity.roles SET permissions = '{}'");

        var access = await app.Access.ResolveAsync(setup.OfficeId, setup.UserId, tokens.SessionId, CancellationToken.None);

        Assert.Equal(PermissionCatalog.All, access!.Permissions);
        Assert.Null(await app.Access.ResolveAsync(OfficeId.New(), setup.UserId, tokens.SessionId, CancellationToken.None));
        Assert.Null(await app.Access.ResolveAsync(setup.OfficeId, UserId.New(), tokens.SessionId, CancellationToken.None));
        await app.Authentication.LogoutAsync(tokens.RefreshToken, Guid.NewGuid(), CancellationToken.None);
        Assert.Null(await app.Access.ResolveAsync(setup.OfficeId, setup.UserId, tokens.SessionId, CancellationToken.None));
    }

    private async Task<Installation> NewInstallationAsync()
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        var options = new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connectionString).Options;
        await using (var context = new IdentityDbContext(options, new TestTenantContext(null)))
        {
            await context.Database.MigrateAsync();
        }

        return new Installation(connectionString, options);
    }

    private sealed class Installation
    {
        private readonly string _connectionString;
        private readonly DbContextOptions<IdentityDbContext> _options;
        private readonly RecoveryService _recovery;

        public Installation(string connectionString, DbContextOptions<IdentityDbContext> options)
        {
            _connectionString = connectionString;
            _options = options;
            var directory = new OfficeDirectory(options);
            var stores = new AuthenticationStoreFactory(options);
            var hasher = new IdentityPasswordHasher();
            var rules = new AuthenticationOptions();
            Setup = new SetupService(directory, stores, hasher, TimeProvider.System, rules);
            _recovery = new RecoveryService(directory, stores, hasher, TimeProvider.System, rules);
            Authentication = new AuthenticationService(stores, hasher, TimeProvider.System, rules);
            Access = new AccessService(directory, stores, TimeProvider.System);
        }

        public SetupService Setup { get; }

        public AuthenticationService Authentication { get; }

        public AccessService Access { get; }

        public Task<Result<SetupOutcome>> SetUpAsync(string userName = "master") =>
            Setup.SetUpAsync(userName, "Master", Password, Guid.NewGuid(), CancellationToken.None);

        public Task<Result<LoginOutcome>> LoginAsync(SetupOutcome setup, string password) =>
            Authentication.LoginAsync(setup.OfficeId, setup.UserId, password, Guid.NewGuid(), CancellationToken.None);

        public Task<Result<SessionTokens>> RefreshAsync(string token) =>
            Authentication.RefreshAsync(token, Guid.NewGuid(), CancellationToken.None);

        public Task<Result<RecoveryOutcome>> RecoverAsync(string code) =>
            _recovery.RecoverMasterPasswordAsync(code, NewPassword, Guid.NewGuid(), CancellationToken.None);

        public IdentityDbContext Context(OfficeId officeId) => new(_options, new TestTenantContext(officeId));

        public async Task ExecuteAsync(string sql)
        {
            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }

        public async Task<long> CountAsync(string table)
        {
            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"SELECT count(*) FROM identity.{table}", connection);
            return (long)(await command.ExecuteScalarAsync())!;
        }

        public async Task<string> DumpAsync()
        {
            await using var connection = new NpgsqlConnection(_connectionString);
            await connection.OpenAsync();
            var dump = new System.Text.StringBuilder();
            foreach (var table in new[] { "offices", "users", "roles", "access_events" })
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
}
