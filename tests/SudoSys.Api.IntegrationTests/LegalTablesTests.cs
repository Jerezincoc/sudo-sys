using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SudoSys.Payroll.Application;
using SudoSys.Payroll.Domain.Tests;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class LegalTablesTests(PostgreSql database)
{
    [Fact]
    public async Task MigrateSemeiaAsMesmasTabelasDosTestesDeCalculoSemConferencia()
    {
        await using var app = await ApiApp.StartAsync(database);
        await using var scope = app.Services.CreateAsyncScope();

        var legal = await scope.ServiceProvider.GetRequiredService<ILegalTableStore>().LoadAsync(default);

        Assert.Equivalent(OfficialTables.All, legal.Tables, strict: true);
        Assert.Empty(legal.Verified);
    }

    [Theory]
    [InlineData("INSERT INTO payroll.fgts_tables (effective_from, source, officially_verified, rate) VALUES ('1990-05-01', 'x', false, 0.08)")]
    [InlineData("INSERT INTO payroll.fgts_tables (effective_from, source, officially_verified, rate) VALUES ('2026-01-02', 'x', false, 0.08)")]
    public async Task BancoRecusaVigenciaRepetidaOuForaDoPrimeiroDiaDoMes(string sql)
    {
        await using var app = await ApiApp.StartAsync(database);

        await Assert.ThrowsAsync<PostgresException>(() => PostgreSql.ExecuteAsync(app.ConnectionString, sql));
    }

    [Fact]
    public async Task HistoricoDeMigrationsFicaNoSchemaDaFolha()
    {
        await using var app = await ApiApp.StartAsync(database);

        await PostgreSql.ExecuteAsync(app.ConnectionString, "SELECT 1 FROM payroll.\"__EFMigrationsHistory\"");
    }
}
