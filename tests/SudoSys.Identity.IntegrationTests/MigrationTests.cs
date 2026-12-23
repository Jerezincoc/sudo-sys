using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

[Collection(PostgreSqlFixtureGroup.Name)]
public sealed class MigrationTests(PostgreSqlFixture database)
{
    private static readonly Guid Office = Guid.NewGuid();
    private static readonly Guid RoleWithPermissions = Guid.NewGuid();
    private static readonly Guid SystemRole = Guid.NewGuid();
    private static readonly Guid ScopedUser = Guid.NewGuid();
    private static readonly Guid UnscopedUser = Guid.NewGuid();
    private static readonly Guid[] Companies = [Guid.NewGuid(), Guid.NewGuid()];

    [Fact]
    public async Task UpgradesFromInitialIdentityKeepingData()
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        await using var context = CreateContext(connectionString);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("InitialIdentity");

        await ExecuteAsync(connectionString, $"""
            INSERT INTO identity.roles (id, office_id, name, is_system) VALUES
                ('{RoleWithPermissions}', '{Office}', 'Custom', false),
                ('{SystemRole}', NULL, 'System', true);
            INSERT INTO identity.role_permissions (role_id, permission, office_id) VALUES
                ('{RoleWithPermissions}', 'identity.users.view', '{Office}'),
                ('{RoleWithPermissions}', 'identity.roles.view', '{Office}');
            {InsertUser(ScopedUser, "scoped", RoleWithPermissions, scopeAll: false)}
            {InsertUser(UnscopedUser, "unscoped", SystemRole, scopeAll: true)}
            INSERT INTO identity.user_company_scope (user_id, company_id, office_id) VALUES
                ('{ScopedUser}', '{Companies[0]}', '{Office}'),
                ('{ScopedUser}', '{Companies[1]}', '{Office}');
            """);

        await migrator.MigrateAsync();

        var role = await context.Set<Role>().SingleAsync(candidate => candidate.Name == "Custom");
        Assert.Equal(
            ["identity.roles.view", "identity.users.view"],
            role.Permissions.Select(permission => permission.Value).Order(StringComparer.Ordinal));
        Assert.Empty((await context.Set<Role>().SingleAsync(candidate => candidate.Name == "System")).Permissions);
        var scoped = await context.Set<User>().SingleAsync(candidate => candidate.UserName == "scoped");
        Assert.False(scoped.CompanyScope.IncludesAll);
        Assert.Equal(Companies.Order(), scoped.CompanyScope.CompanyIds.Select(id => id.Value).Order());
        var unscoped = await context.Set<User>().SingleAsync(candidate => candidate.UserName == "unscoped");
        Assert.True(unscoped.CompanyScope.IncludesAll);
        Assert.Empty(unscoped.CompanyScope.CompanyIds);

        await migrator.MigrateAsync("InitialIdentity");
        Assert.Equal(2L, await ScalarAsync(connectionString, "SELECT count(*) FROM identity.user_company_scope"));
        Assert.Equal(2L, await ScalarAsync(connectionString, "SELECT count(*) FROM identity.role_permissions"));
    }

    [Fact]
    public async Task UpgradeFailsInsteadOfWideningAnEmptySpecificScope()
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        await using var context = CreateContext(connectionString);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("InitialIdentity");
        await ExecuteAsync(connectionString, $"""
            INSERT INTO identity.roles (id, office_id, name, is_system)
            VALUES ('{RoleWithPermissions}', '{Office}', 'Custom', false);
            {InsertUser(ScopedUser, "scoped", RoleWithPermissions, scopeAll: false)}
            """);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync());

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
        Assert.Equal(1L, await ScalarAsync(connectionString, "SELECT count(*) FROM identity.users WHERE NOT company_scope_all"));
    }

    [Fact]
    public async Task UpgradeFailsOnAUserWithoutARole()
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        await using var context = CreateContext(connectionString);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("InitialIdentity");
        await ExecuteAsync(connectionString, InsertUser(ScopedUser, "orphan", Guid.NewGuid(), scopeAll: true));

        var exception = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync());

        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, exception.SqlState);
    }

    private static string InsertUser(Guid id, string userName, Guid roleId, bool scopeAll) => $"""
        INSERT INTO identity.users (id, office_id, user_name, display_name, role_id, status,
            must_change_password, failed_login_count, locked_until, company_scope_all)
        VALUES ('{id}', '{Office}', '{userName}', 'Name', '{roleId}', 'Active', true, 0, NULL, {(scopeAll ? "true" : "false")});
        """;

    private static IdentityDbContext CreateContext(string connectionString) => new(
        new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connectionString).Options,
        new TestTenantContext(OfficeId.From(Office).Value));

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }
}
