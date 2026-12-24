using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SudoSys.Registry.Application;
using SudoSys.Registry.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class SalaryHistoryPersistenceTests(PostgreSql database)
{
    private static readonly Guid Actor = Guid.NewGuid();
    private static readonly EmployeeData Employee =
        new("Pessoa de Teste", "12345678909", new DateOnly(2026, 3, 16), 1000m, "Auxiliar");

    [Fact]
    public async Task AMigracaoCriaUmRegistroPorVinculoExistente()
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        var office = Guid.NewGuid();
        var (company, person, employment) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await using var context = Context(connectionString, OfficeId.From(office).Value);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("InitialRegistry");
        await PostgreSql.ExecuteAsync(connectionString, $"""
            INSERT INTO registry.companies (id, office_id, legal_name, cnpj)
                VALUES ('{company}', '{office}', 'Empresa', '12ABC34501DE35');
            INSERT INTO registry.people (id, office_id, name, cpf)
                VALUES ('{person}', '{office}', 'Pessoa de Teste', '12345678909');
            INSERT INTO registry.employments
                (id, office_id, company_id, person_id, admission_date, base_salary, job_title)
                VALUES ('{employment}', '{office}', '{company}', '{person}', '2024-07-19', 2500.50, 'Auxiliar');
            """);

        await migrator.MigrateAsync();

        var row = await ScalarAsync(connectionString, """
            SELECT concat_ws('|', employment_id, effective_from, base_salary, job_title, created_by IS NULL)
            FROM registry.salary_records
            """);
        Assert.Equal($"{employment}|2024-07-01|2500.50|Auxiliar|t", row);

        // A volta leva o valor vigente para as colunas antigas, e a ida continua possível.
        await migrator.MigrateAsync("InitialRegistry");
        Assert.Equal("2500.50|Auxiliar", await ScalarAsync(
            connectionString, "SELECT concat_ws('|', base_salary, job_title) FROM registry.employments"));
        await migrator.MigrateAsync();
    }

    [Fact]
    public async Task HistoricoECorrecoesSaoGravadosEATrilhaSoAceitaInsercao()
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        var office = OfficeId.New();
        await using (var context = Context(connectionString, office))
        {
            await context.Database.MigrateAsync();
        }

        var company = (await RunAsync(connectionString, office, service => service.CreateCompanyAsync(
            CompanyAccess.All, Actor, new CompanyData("Empresa Um", "12ABC34501DE35"), default))).Value;
        var employee = (await RunAsync(connectionString, office, service => service.CreateEmployeeAsync(
            CompanyAccess.All, Actor, company.Id, Employee, default))).Value;

        var corrected = await RunAsync(connectionString, office, service => service.ChangeSalaryAsync(
            CompanyAccess.All, Actor, employee.Id, new SalaryChangeData("03/2026", 1100m, "Auxiliar", "Digitação"),
            employee.Version, default));
        var stale = await RunAsync(connectionString, office, service => service.ChangeSalaryAsync(
            CompanyAccess.All, Actor, employee.Id, new SalaryChangeData("05/2026", 1200m, "Auxiliar", null),
            employee.Version, default));

        Assert.True(corrected.IsSuccess);
        Assert.NotEqual(employee.Version, corrected.Value.Version);
        Assert.Equal(RegistryErrors.Conflict, stale.Error);
        Assert.Equal($"{Actor}|1000.00|1100.00|Digitação", await ScalarAsync(connectionString, """
            SELECT concat_ws('|', changed_by, base_salary_before, base_salary_after, reason_after)
            FROM registry.salary_corrections
            """));
        foreach (var sql in new[]
        {
            "UPDATE registry.salary_corrections SET base_salary_before = 1",
            "DELETE FROM registry.salary_corrections",
            "TRUNCATE registry.salary_corrections"
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(
                () => PostgreSql.ExecuteAsync(connectionString, sql));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        }
    }

    [Fact]
    public async Task OMesCorrenteEODeSaoPaulo()
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        var office = OfficeId.New();
        await using (var context = Context(connectionString, office))
        {
            await context.Database.MigrateAsync();
        }

        // 01h UTC de 1º de maio ainda é 30 de abril no Brasil.
        var time = new FixedTime(new DateTimeOffset(2026, 5, 1, 1, 0, 0, TimeSpan.Zero));
        var company = (await RunAsync(connectionString, office, service => service.CreateCompanyAsync(
            CompanyAccess.All, Actor, new CompanyData("Empresa Um", "12ABC34501DE35"), default), time)).Value;
        var employee = (await RunAsync(connectionString, office, service => service.CreateEmployeeAsync(
            CompanyAccess.All, Actor, company.Id, Employee, default), time)).Value;
        await RunAsync(connectionString, office, service => service.EditEmployeeAsync(
            CompanyAccess.All, Actor, employee.Id, Employee with { BaseSalary = 2000m }, employee.Version, default), time);

        var history = await RunAsync(connectionString, office, service => service.GetSalaryHistoryAsync(
            CompanyAccess.All, employee.Id, default), time);

        Assert.Equal(["04/2026", "03/2026"], history.Value.Items.Select(item => item.EffectiveFrom));
    }

    private static RegistryDbContext Context(string connectionString, OfficeId office)
    {
        var options = new DbContextOptionsBuilder<RegistryDbContext>();
        options.UseRegistryNpgsql(connectionString);
        return new RegistryDbContext(options.Options, new Tenant(office));
    }

    private static async Task<T> RunAsync<T>(
        string connectionString, OfficeId office, Func<RegistryService, Task<T>> action, TimeProvider? time = null)
    {
        var services = new ServiceCollection().AddScoped<ITenantContext>(_ => new Tenant(office));
        if (time is not null)
        {
            services.AddSingleton(time);
        }

        await using var provider = services.AddRegistry(connectionString).BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<RegistryService>());
    }

    private static async Task<string?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (string?)await command.ExecuteScalarAsync();
    }

    private sealed record Tenant(OfficeId? OfficeId) : ITenantContext;

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
