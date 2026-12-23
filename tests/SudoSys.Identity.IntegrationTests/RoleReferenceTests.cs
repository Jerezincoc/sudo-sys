using Microsoft.EntityFrameworkCore;
using Npgsql;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

[Collection(PostgreSqlFixtureGroup.Name)]
public sealed class RoleReferenceTests(PostgreSqlFixture database)
{
    [Fact]
    public async Task UserCannotReferenceARoleThatDoesNotExist()
    {
        var officeId = OfficeId.New();
        var neverSaved = Role.CreateCustom(officeId, "Ghost", []).Value;
        var user = User.Create(officeId, $"u{Guid.NewGuid():N}", "Orphan", neverSaved, CompanyScope.All()).Value;

        await using var context = database.CreateContext(new TestTenantContext(officeId));
        await new UserRepository(context).AddAsync(user, CancellationToken.None);
        var exception = await Assert.ThrowsAsync<DbUpdateException>(
            () => new UnitOfWork(context).SaveChangesAsync(CancellationToken.None));

        var postgres = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, postgres.SqlState);
    }

    [Fact]
    public async Task UserCanUseASystemRole()
    {
        var officeId = OfficeId.New();
        var id = Guid.NewGuid();
        await using var context = database.CreateContext(new TestTenantContext(officeId));
        await context.Database.ExecuteSqlAsync($"""
            INSERT INTO identity.roles (id, office_id, name, is_system, permissions)
            VALUES ({id}, NULL, 'System', true, ARRAY[]::text[])
            """);
        var system = await new RoleRepository(context).GetByIdAsync(RoleId.From(id).Value, CancellationToken.None);
        var user = User.Create(officeId, $"u{Guid.NewGuid():N}", "System", system!, CompanyScope.All()).Value;

        await new UserRepository(context).AddAsync(user, CancellationToken.None);

        Assert.Equal(1, await new UnitOfWork(context).SaveChangesAsync(CancellationToken.None));
    }
}
