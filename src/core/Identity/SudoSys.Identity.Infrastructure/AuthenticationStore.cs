using Microsoft.EntityFrameworkCore;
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

    public Task<Session?> FindSessionAsync(SessionId id, CancellationToken cancellationToken) =>
        context.Set<Session>().SingleOrDefaultAsync(session => session.Id == id, cancellationToken);

    public Task<RefreshToken?> FindRefreshTokenAsync(string tokenHash, CancellationToken cancellationToken) =>
        context.Set<RefreshToken>().SingleOrDefaultAsync(token => token.TokenHash == tokenHash, cancellationToken);

    public async Task<IReadOnlyList<Session>> ListUnrevokedSessionsAsync(UserId userId, CancellationToken cancellationToken) =>
        await context.Set<Session>()
            .Where(session => session.UserId == userId && session.RevokedAt == null)
            .ToListAsync(cancellationToken);

    public void Add(Session session) => context.Add(session);

    public void Add(RefreshToken token) => context.Add(token);

    public void Add(AccessEvent accessEvent) => context.Add(accessEvent);

    public void ForceUpdate(User user) => context.Entry(user).Property(loaded => loaded.FailedLoginCount).IsModified = true;

    public void ForceUpdate(Session session) => context.Entry(session).Property(loaded => loaded.IdleExpiresAt).IsModified = true;

    public async Task SaveChangesAsync(CancellationToken cancellationToken) =>
        await new UnitOfWork(context).SaveChangesAsync(cancellationToken);

    public ValueTask DisposeAsync() => context.DisposeAsync();
}
