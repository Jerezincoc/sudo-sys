using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

[Collection(PostgreSqlFixtureGroup.Name)]
public sealed class CollectionPersistenceTests(PostgreSqlFixture database)
{
    [Fact]
    public async Task GrantSurvivesListingBeforeSaving()
    {
        var officeId = OfficeId.New();
        var role = await AddRoleAsync(officeId, PermissionCatalog.IdentityUsersView);

        await using (var context = database.CreateContext(new TestTenantContext(officeId)))
        {
            var repository = new RoleRepository(context);
            var loaded = await repository.GetByIdAsync(role.Id, CancellationToken.None);
            Assert.True(loaded!.Grant(PermissionCatalog.IdentityUsersEdit).IsSuccess);
            await repository.ListAvailableAsync(CancellationToken.None);
            await new UnitOfWork(context).SaveChangesAsync(CancellationToken.None);
        }

        var reloaded = await LoadRoleAsync(officeId, role.Id);
        Assert.Contains(PermissionCatalog.IdentityUsersEdit, reloaded.Permissions);
        Assert.Contains(PermissionCatalog.IdentityUsersView, reloaded.Permissions);
    }

    [Fact]
    public async Task SynchronousSaveChangesPersistsCollections()
    {
        var officeId = OfficeId.New();
        var role = Role.CreateCustom(officeId, UniqueName(), [PermissionCatalog.IdentityUsersView]).Value;
        var company = CompanyId.New();
        var user = User.Create(
            officeId, UniqueName(), "Sync", role.Id, CompanyScope.Specific([company]).Value).Value;

        await using (var context = database.CreateContext(new TestTenantContext(officeId)))
        {
            context.Add(role);
            context.Add(user);
            context.SaveChanges();
        }

        Assert.Contains(PermissionCatalog.IdentityUsersView, (await LoadRoleAsync(officeId, role.Id)).Permissions);
        await using (var context = database.CreateContext(new TestTenantContext(officeId)))
        {
            var loaded = await new UserRepository(context).GetByIdAsync(user.Id, CancellationToken.None);
            Assert.Equal([company], loaded!.CompanyScope.CompanyIds);
        }
    }

    [Fact]
    public async Task RoleReadFromDbSetKeepsPermissionsAfterRename()
    {
        var officeId = OfficeId.New();
        var role = await AddRoleAsync(officeId, PermissionCatalog.IdentityUsersView);

        await using (var context = database.CreateContext(new TestTenantContext(officeId)))
        {
            var loaded = await context.Set<Role>().SingleAsync(candidate => candidate.Id == role.Id);
            Assert.True(loaded.Rename("Direct").IsSuccess);
            await context.SaveChangesAsync();
        }

        var reloaded = await LoadRoleAsync(officeId, role.Id);
        Assert.Equal("Direct", reloaded.Name);
        Assert.Equal([PermissionCatalog.IdentityUsersView], reloaded.Permissions);
    }

    [Fact]
    public async Task ReloadingTrackedUserKeepsPendingScopeChange()
    {
        var officeId = OfficeId.New();
        var role = await AddRoleAsync(officeId);
        var user = User.Create(officeId, UniqueName(), "Pending", role.Id, CompanyScope.All()).Value;
        var company = CompanyId.New();

        await using (var context = database.CreateContext(new TestTenantContext(officeId)))
        {
            context.Add(user);
            await context.SaveChangesAsync();
        }

        await using (var context = database.CreateContext(new TestTenantContext(officeId)))
        {
            var repository = new UserRepository(context);
            var loaded = await repository.GetByIdAsync(user.Id, CancellationToken.None);
            Assert.True(loaded!.ChangeScope(CompanyScope.Specific([company]).Value).IsSuccess);
            await repository.GetByIdAsync(user.Id, CancellationToken.None);
            await new UnitOfWork(context).SaveChangesAsync(CancellationToken.None);
        }

        await using (var context = database.CreateContext(new TestTenantContext(officeId)))
        {
            var loaded = await context.Set<User>().SingleAsync(candidate => candidate.Id == user.Id);
            Assert.False(loaded.CompanyScope.IncludesAll);
            Assert.Equal([company], loaded.CompanyScope.CompanyIds);
        }
    }

    [Fact]
    public async Task ListingRolesRunsASingleSqlCommand()
    {
        var officeId = OfficeId.New();
        await AddRoleAsync(officeId, PermissionCatalog.IdentityUsersView);
        await AddRoleAsync(officeId, PermissionCatalog.IdentityRolesView);
        var counter = new CommandCounter();

        await using var context = database.CreateContext(new TestTenantContext(officeId), counter);
        await new RoleRepository(context).ListAvailableAsync(CancellationToken.None);

        Assert.Equal(1, counter.Count);
    }

    private async Task<Role> AddRoleAsync(OfficeId officeId, params Permission[] permissions)
    {
        var role = Role.CreateCustom(officeId, UniqueName(), permissions).Value;
        await using var context = database.CreateContext(new TestTenantContext(officeId));
        await new RoleRepository(context).AddAsync(role, CancellationToken.None);
        await new UnitOfWork(context).SaveChangesAsync(CancellationToken.None);
        return role;
    }

    private async Task<Role> LoadRoleAsync(OfficeId officeId, RoleId id)
    {
        await using var context = database.CreateContext(new TestTenantContext(officeId));
        return (await new RoleRepository(context).GetByIdAsync(id, CancellationToken.None))!;
    }

    private static string UniqueName() => $"u{Guid.NewGuid():N}";

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Count { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }
}
