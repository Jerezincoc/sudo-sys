using Microsoft.EntityFrameworkCore;
using Npgsql;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

[Collection(PostgreSqlFixtureGroup.Name)]
public sealed class SystemRoleTests(PostgreSqlFixture database)
{
    [Fact]
    public async Task OfficeCannotAddASystemRoleThroughTheRepository()
    {
        await using var context = database.CreateContext(new TestTenantContext(OfficeId.New()));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new RoleRepository(context).AddAsync(NewSystemRole(), CancellationToken.None));
    }

    [Fact]
    public async Task OfficeCannotSaveASystemRoleThroughTheContext()
    {
        await using var context = database.CreateContext(new TestTenantContext(OfficeId.New()));
        context.Add(NewSystemRole());

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public async Task OfficeCannotDeleteASystemRole()
    {
        var id = Guid.NewGuid();
        await InsertAsync(id, officeId: null, isSystem: true);
        await using var context = database.CreateContext(new TestTenantContext(OfficeId.New()));
        var role = await new RoleRepository(context).GetByIdAsync(RoleId.From(id).Value, CancellationToken.None);
        context.Remove(role!);

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task DatabaseRejectsSystemFlagInconsistentWithOffice(bool hasOffice, bool isSystem)
    {
        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => InsertAsync(Guid.NewGuid(), hasOffice ? Guid.NewGuid() : null, isSystem));

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
    }

    private static Role NewSystemRole() =>
        Role.CreateSystem($"u{Guid.NewGuid():N}", [PermissionCatalog.IdentityRolesManage]).Value;

    private async Task InsertAsync(Guid id, Guid? officeId, bool isSystem)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "INSERT INTO identity.roles (id, office_id, name, is_system, permissions) VALUES ($1, $2, 'r', $3, '{}')",
            connection);
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid,
            Value = officeId ?? (object)DBNull.Value
        });
        command.Parameters.Add(new NpgsqlParameter<bool> { TypedValue = isSystem });
        await command.ExecuteNonQueryAsync();
    }
}
