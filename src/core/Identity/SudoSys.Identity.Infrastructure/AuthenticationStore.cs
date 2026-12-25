using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Infrastructure;

public sealed class AuthenticationStoreFactory(DbContextOptions<IdentityDbContext> options) : IAuthenticationStoreFactory
{
    public IAuthenticationStore Open(OfficeId officeId) =>
        new AuthenticationStore(new IdentityDbContext(options, new FixedTenantContext(officeId)));

    private sealed class FixedTenantContext(OfficeId officeId) : ITenantContext
    {
        public OfficeId? OfficeId { get; } = officeId;
    }
}

internal sealed class AuthenticationStore(IdentityDbContext context) : IAuthenticationStore
{
    public Task<User?> FindUserAsync(UserId id, CancellationToken cancellationToken) =>
        context.Users.SingleOrDefaultAsync(user => user.Id == id, cancellationToken);

    public Task<User?> FindUserByNameAsync(string userName, CancellationToken cancellationToken) =>
        context.Users.SingleOrDefaultAsync(user => user.UserName == userName, cancellationToken);

    public Task<Role?> FindRoleAsync(RoleId id, CancellationToken cancellationToken) =>
        context.Roles.SingleOrDefaultAsync(role => role.Id == id, cancellationToken);

    public Task<Office?> FindOfficeAsync(CancellationToken cancellationToken)
    {
        var officeId = context.RequiredOfficeId;
        return context.Offices.SingleOrDefaultAsync(office => office.Id == officeId, cancellationToken);
    }

    public async Task<IReadOnlyList<User>> ListUsersAsync(CancellationToken cancellationToken) =>
        await context.Users.OrderBy(user => user.UserName).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Role>> ListRolesAsync(CancellationToken cancellationToken) =>
        await context.Roles.OrderBy(role => role.Name).ToListAsync(cancellationToken);

    public async Task BeginAdministrationAsync(CancellationToken cancellationToken)
    {
        var database = context.Database;
        await database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var office = context.RequiredOfficeId.Value.ToString();
        await database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({office}, 0))", cancellationToken);
    }

    // NO KEY UPDATE: barra o login, que altera a linha, sem barrar quem só a referencia (eventos).
    public Task LockUserAsync(UserId id, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM identity.users WHERE id = {id.Value} FOR NO KEY UPDATE", cancellationToken);

    public Task CommitAsync(CancellationToken cancellationToken) =>
        context.Database.CommitTransactionAsync(cancellationToken);

    public string VersionOf(Role role) =>
        ((uint)context.Entry(role).Property("Version").CurrentValue!).ToString(CultureInfo.InvariantCulture);

    public async Task<bool> TrySaveRoleAsync(CancellationToken cancellationToken)
    {
        try
        {
            await SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: RoleConfiguration.UniqueName
        })
        {
            return false;
        }
    }

    public async Task<bool> TrySaveNewUserAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            TableName: "users"
        })
        {
            return false;
        }
    }

    public void Add(Office office) => context.Add(office);

    public void Add(Role role) => context.Add(role);

    public void Add(User user) => context.Add(user);

    public async Task<bool> TrySaveFirstAccessAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: OfficeConfiguration.SingleRowIndex
        })
        {
            return false;
        }
    }

    public Task<Session?> FindSessionAsync(SessionId id, CancellationToken cancellationToken) =>
        context.Set<Session>().SingleOrDefaultAsync(session => session.Id == id, cancellationToken);

    public Task<RefreshToken?> FindRefreshTokenAsync(string tokenHash, CancellationToken cancellationToken) =>
        context.Set<RefreshToken>().SingleOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

    public void Add(Session session) => context.Add(session);

    public void Add(RefreshToken token) => context.Add(token);

    public void Add(AccessEvent accessEvent) => context.Add(accessEvent);

    public void ForceUpdate(User user) => context.Entry(user).Property(loaded => loaded.FailedLoginCount).IsModified = true;

    public void ForceUpdate(Session session) => context.Entry(session).Property(loaded => loaded.IdleExpiresAt).IsModified = true;

    public async Task RevokeSessionAsync(
        SessionId id,
        SessionRevocationReason reason,
        DateTimeOffset now,
        AccessEvent accessEvent,
        CancellationToken cancellationToken)
    {
        // ReadCommitted explícito: o UPDATE espera a rotação em curso e reavalia a linha em vez de falhar.
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted, cancellationToken);
        var revoked = await context.Set<Session>()
            .Where(session => session.Id == id && session.RevokedAt == null)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(session => session.RevokedAt, now)
                    .SetProperty(session => session.RevokeReason, reason),
                cancellationToken);
        if (revoked == 1)
        {
            context.Add(accessEvent);
            await context.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SaveRevokingSessionsAsync(
        UserId userId,
        SessionRevocationReason reason,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;
        await SaveChangesAsync(cancellationToken);
        await context.Set<Session>()
            .Where(session => session.UserId == userId && session.RevokedAt == null)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(session => session.RevokedAt, now)
                    .SetProperty(session => session.RevokeReason, reason),
                cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken) =>
        await new UnitOfWork(context).SaveChangesAsync(cancellationToken);

    public ValueTask DisposeAsync() => context.DisposeAsync();
}
