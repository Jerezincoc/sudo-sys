using Npgsql;

namespace SudoSys.Api.IntegrationTests;

[CollectionDefinition(Name)]
public sealed class PostgreSqlGroup : ICollectionFixture<PostgreSql>
{
    public const string Name = "api-postgresql";
}

/// <summary>Cria bancos temporários a partir de <c>SUDOSYS_TEST_PG</c> e os remove ao final.</summary>
public sealed class PostgreSql : IAsyncLifetime
{
    private readonly List<string> _databaseNames = [];
    private string _adminConnectionString = string.Empty;

    public Task InitializeAsync()
    {
        var value = Environment.GetEnvironmentVariable("SUDOSYS_TEST_PG");
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(
                "SUDOSYS_TEST_PG must be set with Host, Port, Username and Password, without Database.");
        }

        var builder = new NpgsqlConnectionStringBuilder(value);
        if (!string.IsNullOrWhiteSpace(builder.Database))
        {
            throw new InvalidOperationException("SUDOSYS_TEST_PG must not contain Database.");
        }

        builder.Database = "postgres";
        _adminConnectionString = builder.ConnectionString;
        return Task.CompletedTask;
    }

    public async Task<string> CreateEmptyDatabaseAsync()
    {
        var connectionString = ReserveDatabaseName();
        var databaseName = new NpgsqlConnectionStringBuilder(connectionString).Database;
        await ExecuteAsync(_adminConnectionString, $"CREATE DATABASE \"{databaseName}\"");
        return connectionString;
    }

    /// <summary>Um banco que ainda não existe e é removido ao final se alguém o criar.</summary>
    public string ReserveDatabaseName()
    {
        var databaseName = $"sudosys_api_{Guid.NewGuid():N}";
        lock (_databaseNames)
        {
            _databaseNames.Add(databaseName);
        }

        return new NpgsqlConnectionStringBuilder(_adminConnectionString) { Database = databaseName }.ConnectionString;
    }

    public async Task DisposeAsync()
    {
        foreach (var databaseName in _databaseNames)
        {
            await ExecuteAsync(_adminConnectionString, $"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)");
        }
    }

    public static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
