using Microsoft.EntityFrameworkCore;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

[Collection(PostgreSqlFixtureGroup.Name)]
public sealed class ConcurrencyTests(PostgreSqlFixture database)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ParallelFailedLoginsAreAllCountedUntilTheLock()
    {
        const int Attempts = 20;
        var officeId = OfficeId.New();
        var user = await AddUserAsync(officeId);
        var policy = new LockoutPolicy(5, TimeSpan.FromMinutes(15));
        var allRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readers = 0;

        // Barreira assíncrona: todos leem a mesma versão antes de qualquer gravação.
        async Task<bool> RegisterFailureAsync()
        {
            var firstRead = true;
            while (true)
            {
                await using var context = database.CreateContext(new TestTenantContext(officeId));
                var loaded = (await new UserRepository(context).GetByIdAsync(user.Id, CancellationToken.None))!;
                if (firstRead)
                {
                    firstRead = false;
                    if (Interlocked.Increment(ref readers) == Attempts)
                    {
                        allRead.SetResult();
                    }

                    await allRead.Task;
                }

                var result = loaded.RegisterFailedLogin(Now, policy);
                if (result.IsFailure)
                {
                    Assert.Equal("user.locked", result.Error.Code);
                    return false;
                }

                try
                {
                    await new UnitOfWork(context).SaveChangesAsync(CancellationToken.None);
                    return true;
                }
                catch (ConcurrencyConflictException)
                {
                    // relê e reavalia
                }
            }
        }

        var saved = await Task.WhenAll(Enumerable.Range(0, Attempts).Select(_ => Task.Run(RegisterFailureAsync)));

        Assert.Equal(5, saved.Count(wasSaved => wasSaved));
        Assert.Equal(15, saved.Count(wasSaved => !wasSaved));
        var final = await LoadUserAsync(officeId, user.Id);
        Assert.Equal(5, final.FailedLoginCount);
        Assert.Equal(UserStatus.Locked, final.Status);
    }

    [Fact]
    public async Task StaleFailedLoginDoesNotReactivateADeactivatedUser()
    {
        var officeId = OfficeId.New();
        var user = await AddUserAsync(officeId);

        await using var contextA = database.CreateContext(new TestTenantContext(officeId));
        await using var contextB = database.CreateContext(new TestTenantContext(officeId));
        var userA = (await new UserRepository(contextA).GetByIdAsync(user.Id, CancellationToken.None))!;
        var userB = (await new UserRepository(contextB).GetByIdAsync(user.Id, CancellationToken.None))!;
        Assert.True(userB.Deactivate().IsSuccess);
        await new UnitOfWork(contextB).SaveChangesAsync(CancellationToken.None);

        Assert.True(userA.RegisterFailedLogin(Now, new LockoutPolicy()).IsSuccess);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => new UnitOfWork(contextA).SaveChangesAsync(CancellationToken.None));

        Assert.Empty(contextA.ChangeTracker.Entries());
        var reread = (await new UserRepository(contextA).GetByIdAsync(user.Id, CancellationToken.None))!;
        Assert.Equal(UserStatus.Deactivated, reread.Status);
    }

    [Fact]
    public async Task StaleRoleChangeIsRejected()
    {
        var officeId = OfficeId.New();
        var role = Role.CreateCustom(officeId, $"u{Guid.NewGuid():N}", []).Value;
        await using (var context = database.CreateContext(new TestTenantContext(officeId)))
        {
            await new RoleRepository(context).AddAsync(role, CancellationToken.None);
            await new UnitOfWork(context).SaveChangesAsync(CancellationToken.None);
        }

        await using var contextA = database.CreateContext(new TestTenantContext(officeId));
        await using var contextB = database.CreateContext(new TestTenantContext(officeId));
        var roleA = (await new RoleRepository(contextA).GetByIdAsync(role.Id, CancellationToken.None))!;
        var roleB = (await new RoleRepository(contextB).GetByIdAsync(role.Id, CancellationToken.None))!;
        Assert.True(roleB.Grant(PermissionCatalog.IdentityUsersView).IsSuccess);
        await new UnitOfWork(contextB).SaveChangesAsync(CancellationToken.None);

        Assert.True(roleA.Grant(PermissionCatalog.IdentityRolesView).IsSuccess);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => new UnitOfWork(contextA).SaveChangesAsync(CancellationToken.None));
    }

    private async Task<User> AddUserAsync(OfficeId officeId)
    {
        var user = User.Create(officeId, $"u{Guid.NewGuid():N}", "Concurrent", await database.AddRoleAsync(officeId), CompanyScope.All()).Value;
        await using var context = database.CreateContext(new TestTenantContext(officeId));
        await new UserRepository(context).AddAsync(user, CancellationToken.None);
        await new UnitOfWork(context).SaveChangesAsync(CancellationToken.None);
        return user;
    }

    private async Task<User> LoadUserAsync(OfficeId officeId, UserId id)
    {
        await using var context = database.CreateContext(new TestTenantContext(officeId));
        return (await new UserRepository(context).GetByIdAsync(id, CancellationToken.None))!;
    }
}
