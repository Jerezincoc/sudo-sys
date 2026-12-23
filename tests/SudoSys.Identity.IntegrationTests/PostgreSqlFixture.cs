using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class PostgreSqlFixtureGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "identity-postgresql";
}

public sealed class PostgreSqlFixture : IAsyncLifetime
{
    private string? _adminConnectionString;
    private readonly List<string> _databaseNames = [];

    public string ConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        _adminConnectionString = Environment.GetEnvironmentVariable("SUDOSYS_TEST_PG");
        if (string.IsNullOrWhiteSpace(_adminConnectionString))
        {
            throw new InvalidOperationException(
                "SUDOSYS_TEST_PG must be set with Host, Port, Username and Password, without Database.");
        }

        var adminBuilder = new NpgsqlConnectionStringBuilder(_adminConnectionString);
        if (!string.IsNullOrWhiteSpace(adminBuilder.Database))
        {
            throw new InvalidOperationException("SUDOSYS_TEST_PG must not contain Database.");
        }

        adminBuilder.Database = "postgres";
        _adminConnectionString = adminBuilder.ConnectionString;
        ConnectionString = await CreateEmptyDatabaseAsync();

        await using var context = CreateContext(new TestTenantContext(OfficeId.New()));
        await context.Database.MigrateAsync();
    }

    /// <summary>Banco vazio, sem migrations, removido ao final junto com os demais.</summary>
    public async Task<string> CreateEmptyDatabaseAsync()
    {
        var databaseName = $"sudosys_identity_{Guid.NewGuid():N}";

        await using (var connection = new NpgsqlConnection(_adminConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
            await command.ExecuteNonQueryAsync();
        }

        _databaseNames.Add(databaseName);
        return new NpgsqlConnectionStringBuilder(_adminConnectionString) { Database = databaseName }.ConnectionString;
    }

    public async Task DisposeAsync()
    {
        if (_databaseNames.Count == 0)
        {
            return;
        }

        await using var connection = new NpgsqlConnection(_adminConnectionString);
        await connection.OpenAsync();
        foreach (var databaseName in _databaseNames)
        {
            await using var command = new NpgsqlCommand($"DROP DATABASE \"{databaseName}\" WITH (FORCE)", connection);
            await command.ExecuteNonQueryAsync();
        }
    }

    /// <summary>Grava um perfil do escritório, exigido pela chave estrangeira de todo usuário.</summary>
    public async Task<Role> AddRoleAsync(OfficeId officeId)
    {
        var role = Role.CreateCustom(officeId, $"r{Guid.NewGuid():N}", []).Value;
        await using var context = CreateContext(new TestTenantContext(officeId));
        context.Add(role);
        await context.SaveChangesAsync();
        return role;
    }

    public IdentityDbContext CreateContext(ITenantContext tenantContext, params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql(ConnectionString)
            .AddInterceptors(interceptors)
            .Options;
        return new IdentityDbContext(options, tenantContext);
    }
}

internal sealed class TestTenantContext(OfficeId? officeId) : ITenantContext
{
    public OfficeId? OfficeId { get; } = officeId;
}
