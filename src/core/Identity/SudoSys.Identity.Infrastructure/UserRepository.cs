using Microsoft.EntityFrameworkCore;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;

namespace SudoSys.Identity.Infrastructure;

public sealed class UserRepository(IdentityDbContext context) : IUserRepository
{
    public Task<User?> GetByIdAsync(UserId id, CancellationToken cancellationToken) =>
        context.Users.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

    public Task<User?> GetByUserNameAsync(string userName, CancellationToken cancellationToken)
    {
        var normalizedUserName = userName.ToLowerInvariant();
        return context.Users.SingleOrDefaultAsync(
            candidate => candidate.UserName == normalizedUserName,
            cancellationToken);
    }

    public async Task AddAsync(User user, CancellationToken cancellationToken)
    {
        context.EnsureCurrentOffice(user.OfficeId);
        await context.Users.AddAsync(user, cancellationToken);
    }
}
