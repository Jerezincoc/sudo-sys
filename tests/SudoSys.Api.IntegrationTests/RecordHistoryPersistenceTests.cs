using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using SudoSys.Registry.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class RecordHistoryPersistenceTests(PostgreSql database)
{
    [Fact]
    public async Task AMigracaoNaoInventaTrilhaEEnxergaAsJaGravadas()
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        var office = Guid.NewGuid();
        var (company, person, employment, salary) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var options = new DbContextOptionsBuilder<RegistryDbContext>();
        options.UseRegistryNpgsql(connectionString);
        await using var context = new RegistryDbContext(options.Options, new Tenant(OfficeId.From(office).Value));
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("Termination");
        await PostgreSql.ExecuteAsync(connectionString, $"""
            INSERT INTO registry.companies (id, office_id, legal_name, cnpj)
                VALUES ('{company}', '{office}', 'Empresa', '12ABC34501DE35');
            INSERT INTO registry.people (id, office_id, name, cpf)
                VALUES ('{person}', '{office}', 'Pessoa de Teste', '12345678909');
            INSERT INTO registry.employments (id, office_id, company_id, person_id, admission_date, salary_revision)
                VALUES ('{employment}', '{office}', '{company}', '{person}', '2024-07-19', 1);
            INSERT INTO registry.salary_records
                (id, office_id, employment_id, effective_from, base_salary, job_title, created_at)
                VALUES ('{salary}', '{office}', '{employment}', '2024-07-01', 2600, 'Auxiliar', now());
            INSERT INTO registry.salary_corrections
                (id, office_id, employment_id, salary_record_id, effective_from_before, effective_from_after,
                 base_salary_before, base_salary_after, job_title_before, job_title_after,
                 reason_before, reason_after, changed_by, changed_at)
                VALUES ('{Guid.NewGuid()}', '{office}', '{employment}', '{salary}', '2024-07-01', '2024-07-01',
                 2500, 2600, 'Auxiliar', 'Auxiliar', NULL, 'Digitação', '{Guid.NewGuid()}', '2026-01-02 10:00Z');
            INSERT INTO registry.termination_changes
                (id, office_id, employment_id, date_after, reason_after, changed_by, changed_at)
                VALUES ('{Guid.NewGuid()}', '{office}', '{employment}', '2026-02-27', 'Pedido',
                 '{Guid.NewGuid()}', '2026-01-03 10:00Z');
            """);

        await migrator.MigrateAsync();

        Assert.Equal(
            "salary_correction:baseSalary:2500.00>2600.00,salary_correction:reason:>Digitação,"
            + "termination:terminationDate:>2026-02-27,termination:terminationReason:>Pedido",
            await TextAsync(connectionString, """
                SELECT string_agg(concat(source, ':', field, ':', value_before, '>', value_after), ','
                    ORDER BY source, field)
                FROM registry.history_entries
                """));

        await migrator.MigrateAsync("Termination");
        await migrator.MigrateAsync();
    }

    [Fact]
    public async Task CriacaoEEdicaoGravamTrilhaQueSoAceitaInsercao()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (company, employee) = await TerminationTests.HireAsync(browser, "2026-03-16");
        var companies = await Browser.JsonAsync(await browser.GetAsync("/companies"));

        await browser.PutAsync($"/companies/{company}", new
        {
            legalName = "Empresa Nova", cnpj = "12ABC34501DE35",
            version = companies.GetProperty("items")[0].GetProperty("version").GetString()
        });
        var edited = await browser.PutAsync($"/employees/{employee.GetProperty("id").GetGuid()}", new
        {
            name = "Outro Nome", cpf = "12345678909", admissionDate = "2026-03-17", baseSalary = 3000m,
            jobTitle = "Auxiliar", version = employee.GetProperty("version").GetString()
        });
        edited.EnsureSuccessStatusCode();
        var current = await Browser.JsonAsync(edited);
        // Regravar o mesmo conteúdo não gera linha.
        (await browser.PutAsync($"/employees/{employee.GetProperty("id").GetGuid()}", new
        {
            name = "Outro Nome", cpf = "12345678909", admissionDate = "2026-03-17", baseSalary = 3000m,
            jobTitle = "Auxiliar", version = current.GetProperty("version").GetString()
        })).EnsureSuccessStatusCode();

        Assert.Equal(
            "company:created:cnpj:>12ABC34501DE35,company:created:legalName:>Empresa Um,"
            + "company:updated:legalName:Empresa Um>Empresa Nova,"
            + "employment:created:admissionDate:>2026-03-16,"
            + "employment:updated:admissionDate:2026-03-16>2026-03-17,"
            + "person:created:cpf:>12345678909,person:created:name:>Pessoa de Teste,"
            + "person:updated:name:Pessoa de Teste>Outro Nome",
            await TextAsync(app.ConnectionString, """
                SELECT string_agg(concat(record_type, ':', operation, ':', field, ':', value_before, '>', value_after),
                    ',' ORDER BY record_type, operation, field)
                FROM registry.record_changes WHERE field <> 'personId'
                """));
        Assert.Equal("t", await TextAsync(app.ConnectionString, """
            SELECT bool_and(changed_by::text <> '00000000-0000-0000-0000-000000000000')::text::char(1)
            FROM registry.record_changes
            """));
        foreach (var sql in new[]
        {
            "UPDATE registry.record_changes SET value_after = 'x'",
            "DELETE FROM registry.record_changes", "TRUNCATE registry.record_changes"
        })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(
                () => PostgreSql.ExecuteAsync(app.ConnectionString, sql));
            Assert.Equal(PostgresErrorCodes.RestrictViolation, refused.SqlState);
        }
    }

    private static async Task<string?> TextAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (string?)await command.ExecuteScalarAsync();
    }

    private sealed record Tenant(OfficeId? OfficeId) : ITenantContext;
}
