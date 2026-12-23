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

        var scopeBefore = await RowsAsync(connectionString, ScopeRows);
        var permissionsBefore = await RowsAsync(connectionString, PermissionRows);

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
        Assert.Equal(scopeBefore, await RowsAsync(connectionString, ScopeRows));
        Assert.Equal(permissionsBefore, await RowsAsync(connectionString, PermissionRows));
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

    [Theory]
    [InlineData("orphan")]
    [InlineData("other-office")]
    public async Task UpgradeFailsOnAnInvalidUserRoleBeforeDroppingAnything(string problem)
    {
        var (connectionString, migrator, context) = await SeedOfficeRoleAsync();
        await using var _ = context;
        var roleId = Guid.NewGuid();
        if (problem == "other-office")
        {
            await ExecuteAsync(connectionString, $"""
                INSERT INTO identity.roles (id, office_id, name, is_system)
                VALUES ('{roleId}', '{Guid.NewGuid()}', 'Foreign', false);
                """);
        }

        await ExecuteAsync(connectionString, InsertUser(UnscopedUser, "invalid", roleId, scopeAll: true));

        await AssertUpgradeRefusedKeepingOldTablesAsync(connectionString, migrator);
    }

    [Theory]
    [InlineData("identity.role_permissions")]
    [InlineData("identity.user_company_scope")]
    public async Task UpgradeFailsOnAChildRowFromAnotherOffice(string table)
    {
        var (connectionString, migrator, context) = await SeedOfficeRoleAsync();
        await using var _ = context;
        await ExecuteAsync(connectionString, $"UPDATE {table} SET office_id = '{Guid.NewGuid()}'");

        await AssertUpgradeRefusedKeepingOldTablesAsync(connectionString, migrator);
    }

    [Fact]
    public async Task UpgradeWaitsForAnUncommittedRevocationInsteadOfUndoingIt()
    {
        var (connectionString, migrator, context) = await SeedOfficeRoleAsync();
        await using var _ = context;
        await using var revoker = new NpgsqlConnection(connectionString);
        await revoker.OpenAsync();
        await using var transaction = await revoker.BeginTransactionAsync();
        await using (var revoke = new NpgsqlCommand("DELETE FROM identity.role_permissions", revoker, transaction))
        {
            await revoke.ExecuteNonQueryAsync();
        }

        var upgrade = Task.Run(() => migrator.MigrateAsync());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        while ((long)(await ScalarAsync(connectionString, BlockedSessions))! == 0)
        {
            await Task.Delay(20, timeout.Token);
        }

        await transaction.CommitAsync(timeout.Token);
        await upgrade;

        var role = await context.Set<Role>().SingleAsync(timeout.Token);
        Assert.Empty(role.Permissions);
    }

    [Fact]
    public async Task UpgradeFailsInsteadOfTruncatingALongDisplayName()
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        await using var context = CreateContext(connectionString);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("UserRoleForeignKey");
        var longName = new string('a', User.MaxDisplayNameLength + 1);
        await ExecuteAsync(connectionString, $"""
            INSERT INTO identity.roles (id, office_id, name, is_system, permissions)
            VALUES ('{RoleWithPermissions}', '{Office}', 'Custom', false, '{EmptyArray}');
            INSERT INTO identity.users (id, office_id, user_name, display_name, role_id, status,
                must_change_password, failed_login_count, company_scope_all, company_ids)
            VALUES ('{ScopedUser}', '{Office}', 'long', '{longName}', '{RoleWithPermissions}', 'Active',
                true, 0, true, '{EmptyArray}');
            """);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync());

        Assert.Equal(PostgresErrorCodes.StringDataRightTruncation, exception.SqlState);
        Assert.Equal(longName, await ScalarAsync(connectionString, "SELECT display_name FROM identity.users"));
    }

    private const string EmptyArray = "{}";

    private const string ScopeRows =
        "SELECT concat_ws('|', user_id, company_id, office_id) FROM identity.user_company_scope ORDER BY 1";

    private const string PermissionRows =
        "SELECT concat_ws('|', role_id, permission, office_id) FROM identity.role_permissions ORDER BY 1";

    private const string BlockedSessions = """
        SELECT count(*) FROM pg_stat_activity
        WHERE datname = current_database() AND wait_event_type = 'Lock'
        """;

    /// <summary>Banco em InitialIdentity com um perfil, uma permissão e um usuário com uma empresa.</summary>
    private async Task<(string ConnectionString, IMigrator Migrator, IdentityDbContext Context)> SeedOfficeRoleAsync()
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        var context = CreateContext(connectionString);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("InitialIdentity");
        await ExecuteAsync(connectionString, $"""
            INSERT INTO identity.roles (id, office_id, name, is_system)
            VALUES ('{RoleWithPermissions}', '{Office}', 'Custom', false);
            INSERT INTO identity.role_permissions (role_id, permission, office_id)
            VALUES ('{RoleWithPermissions}', 'identity.users.view', '{Office}');
            {InsertUser(ScopedUser, "scoped", RoleWithPermissions, scopeAll: false)}
            INSERT INTO identity.user_company_scope (user_id, company_id, office_id)
            VALUES ('{ScopedUser}', '{Companies[0]}', '{Office}');
            """);
        return (connectionString, migrator, context);
    }

    private static async Task AssertUpgradeRefusedKeepingOldTablesAsync(string connectionString, IMigrator migrator)
    {
        var scopeBefore = await RowsAsync(connectionString, ScopeRows);
        var permissionsBefore = await RowsAsync(connectionString, PermissionRows);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync());

        Assert.Equal(PostgresErrorCodes.RaiseException, exception.SqlState);
        Assert.Equal(scopeBefore, await RowsAsync(connectionString, ScopeRows));
        Assert.Equal(permissionsBefore, await RowsAsync(connectionString, PermissionRows));
    }

    private static async Task<List<string>> RowsAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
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
