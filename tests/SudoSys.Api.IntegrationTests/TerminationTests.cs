using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using SudoSys.Registry.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class TerminationTests(PostgreSql database)
{
    [Fact]
    public async Task AMigracaoPreservaOsVinculosExistentesSemDesligamento()
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        var office = Guid.NewGuid();
        var (company, person, employment) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var options = new DbContextOptionsBuilder<RegistryDbContext>();
        options.UseRegistryNpgsql(connectionString);
        await using var context = new RegistryDbContext(options.Options, new Tenant(OfficeId.From(office).Value));
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("SalaryHistory");
        await PostgreSql.ExecuteAsync(connectionString, $"""
            INSERT INTO registry.companies (id, office_id, legal_name, cnpj)
                VALUES ('{company}', '{office}', 'Empresa', '12ABC34501DE35');
            INSERT INTO registry.people (id, office_id, name, cpf)
                VALUES ('{person}', '{office}', 'Pessoa de Teste', '12345678909');
            INSERT INTO registry.employments (id, office_id, company_id, person_id, admission_date, salary_revision)
                VALUES ('{employment}', '{office}', '{company}', '{person}', '2024-07-19', 1);
            INSERT INTO registry.salary_records
                (id, office_id, employment_id, effective_from, base_salary, job_title, created_at)
                VALUES ('{Guid.NewGuid()}', '{office}', '{employment}', '2024-07-01', 2500, 'Auxiliar', now());
            """);

        await migrator.MigrateAsync();

        Assert.Equal("2024-07-19|1|t", await TextAsync(connectionString, """
            SELECT concat_ws('|', admission_date, salary_revision, termination_date IS NULL AND termination_reason IS NULL)
            FROM registry.employments
            """));
        foreach (var sql in new[]
        {
            "UPDATE registry.employments SET termination_date = '2024-07-18', termination_reason = 'x'",
            "UPDATE registry.employments SET termination_date = '2025-01-01'"
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(
                () => PostgreSql.ExecuteAsync(connectionString, sql));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        }

        await migrator.MigrateAsync("SalaryHistory");
        await migrator.MigrateAsync();
    }

    [Fact]
    public async Task RegistraCorrigeERemoveComTrilhaSoDeInsercao()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, employee) = await HireAsync(browser, "2026-03-16");
        var path = $"/employees/{Id(employee)}/termination";

        var saved = await Browser.JsonAsync(await browser.PutAsync(path, Body("2026-08-14", "Pedido", employee)));
        var stale = await browser.PutAsync(path, Body("2026-08-15", "Outra", employee));
        var removed = await Browser.JsonAsync(await browser.PutAsync(path, Body(null, null, saved)));
        var listed = await Browser.JsonAsync(await browser.GetAsync("/employees"));

        Assert.Equal(("2026-08-14", "Pedido"), (Text(saved, "terminationDate"), Text(saved, "terminationReason")));
        Assert.NotEqual(Text(employee, "version"), Text(saved, "version"));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(JsonValueKind.Null, removed.GetProperty("terminationDate").ValueKind);
        Assert.Equal(JsonValueKind.Null, listed.GetProperty("items")[0].GetProperty("terminationDate").ValueKind);
        Assert.Equal("2|1|1", await TextAsync(app.ConnectionString, """
            SELECT concat_ws('|', count(*),
                count(*) FILTER (WHERE date_before IS NULL AND date_after = '2026-08-14' AND reason_after = 'Pedido'),
                count(*) FILTER (WHERE date_before = '2026-08-14' AND date_after IS NULL AND reason_before = 'Pedido'))
            FROM registry.termination_changes
            """));
        foreach (var sql in new[]
        {
            "UPDATE registry.termination_changes SET reason_after = 'x'",
            "DELETE FROM registry.termination_changes", "TRUNCATE registry.termination_changes"
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(
                () => PostgreSql.ExecuteAsync(app.ConnectionString, sql));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        }
    }

    [Fact]
    public async Task RecusaDesligamentoAntesDaAdmissaoEAdmissaoDepoisDele()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, employee) = await HireAsync(browser, "2026-03-16");
        var path = $"/employees/{Id(employee)}/termination";

        var early = await browser.PutAsync(path, Body("2026-03-15", "Pedido", employee));
        var silent = await browser.PutAsync(path, Body("2026-08-14", null, employee));
        var saved = await Browser.JsonAsync(await browser.PutAsync(path, Body("2026-03-20", "Pedido", employee)));
        var moved = await browser.PutAsync($"/employees/{Id(employee)}", new
        {
            name = "Pessoa de Teste", cpf = "12345678909", admissionDate = "2026-03-21", baseSalary = 3000m,
            jobTitle = "Auxiliar", version = Text(saved, "version")
        });
        var unknown = await browser.PutAsync($"/employees/{Guid.NewGuid()}/termination", Body("2026-08-14", "x", saved));

        await Refused(early, HttpStatusCode.BadRequest, "employment.termination_before_admission");
        await Refused(silent, HttpStatusCode.BadRequest, "employment.termination_reason.invalid");
        await Refused(moved, HttpStatusCode.Conflict, "employment.admission_after_termination");
        await Refused(unknown, HttpStatusCode.NotFound, "employee.not_found");
    }

    private static object Body(string? date, string? reason, JsonElement employee) =>
        new { terminationDate = date, reason, version = Text(employee, "version") };

    internal static async Task<(Guid Company, JsonElement Employee)> HireAsync(Browser browser, string admission)
    {
        var company = Id(await Browser.JsonAsync(await browser.PostAsync(
            "/companies", new { legalName = "Empresa Um", cnpj = "12ABC34501DE35" })));
        var employee = await Browser.JsonAsync(await browser.PostAsync("/employees", new
        {
            companyId = company, name = "Pessoa de Teste", cpf = "12345678909", admissionDate = admission,
            baseSalary = 3000m, jobTitle = "Auxiliar"
        }));
        return (company, employee);
    }

    private static async Task Refused(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, Text(await Browser.JsonAsync(response), "code"));
    }

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();

    private static async Task<string?> TextAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (string?)await command.ExecuteScalarAsync();
    }

    private sealed record Tenant(OfficeId? OfficeId) : ITenantContext;
}
