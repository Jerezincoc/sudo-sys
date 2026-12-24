using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class PayrollRunApiTests(PostgreSql database)
{
    private const string Runs = "/payroll/runs";

    [Fact]
    public async Task AbreAFolhaUmaVezEListaPorEmpresa()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");

        var created = await browser.PostAsync(Runs, Run(company, "01/2026"));
        var run = await Browser.JsonAsync(created);
        await browser.PostAsync(Runs, Run(company, "02/2026"));
        var again = await browser.PostAsync(Runs, Run(company, "01/2026"));
        var list = await Browser.JsonAsync(await browser.GetAsync($"{Runs}?companyId={company}"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal($"{Runs}/{run.GetProperty("id").GetGuid()}", created.Headers.Location?.ToString());
        Assert.Equal(
            ("01/2026", "01/2026", "monthly", "open"),
            (Text(run, "competence"), Text(run, "paymentMonth"), Text(run, "kind"), Text(run, "state")));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("payroll.run.already_exists", await CodeAsync(again));
        Assert.Equal(
            ["02/2026", "01/2026"],
            list.GetProperty("items").EnumerateArray().Select(item => Text(item, "competence")));
    }

    [Fact]
    public async Task MostraSoQuemJaFoiAdmitidoEImpedeAdmissaoNoMeioDoMes()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        await HireAsync(browser, company, "Ana", "12345678909", "2025-03-10");
        await HireAsync(browser, company, "Bia", "52998224725", "2026-01-12");
        await HireAsync(browser, company, "Caio", "11144477735", "2026-02-01");
        var run = await OpenAsync(browser, company, "01/2026");

        var sheet = await Browser.JsonAsync(await browser.GetAsync($"{Runs}/{run}"));
        var rows = sheet.GetProperty("items").EnumerateArray().ToList();

        Assert.Equal("Empresa Fictícia", Text(sheet.GetProperty("company"), "legalName"));
        Assert.Equal(2, sheet.GetProperty("total").GetInt32());
        Assert.Equal(["Ana", "Bia"], rows.Select(row => Text(row.GetProperty("employment"), "name")));
        Assert.Equal(["payroll.movement.dependents_not_informed"], Codes(rows[0], "warnings"));
        Assert.Empty(Codes(rows[0], "impediments"));
        Assert.Equal(["payroll.movement.month_salary_required"], Codes(rows[1], "impediments"));
        Assert.Equal(JsonValueKind.Null, rows[0].GetProperty("movement").GetProperty("version").ValueKind);
    }

    [Fact]
    public async Task GravaOMovimentoCopiaDependentesEGuardaAntesEDepois()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        var employee = await HireAsync(browser, company, "Ana", "12345678909", "2025-03-10");
        var january = await OpenAsync(browser, company, "01/2026");
        var path = $"{Runs}/{january}/movements/{employee}";
        var bonus = new { description = "Bônus", type = "earning", amount = 150.25m, inss = true, irrf = true, fgts = false };

        var first = await browser.PutAsync(path, Movement(dependents: 2, entries: [bonus]));
        var saved = (await Browser.JsonAsync(first)).GetProperty("movement");
        var stale = await browser.PutAsync(path, Movement(dependents: 1));
        var second = await browser.PutAsync(path, Movement(
            dependents: 2, version: Text(saved, "version"), entries: [bonus, bonus with { description = "Hora extra" }]));
        var changed = (await Browser.JsonAsync(second)).GetProperty("movement");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("payroll.movement.version_conflict", await CodeAsync(stale));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.NotEqual(Text(saved, "version"), Text(changed, "version"));

        var row = await RowAsync(browser, january);
        Assert.Equal(Text(changed, "version"), Text(row.GetProperty("movement"), "version"));
        Assert.Equal(
            ["Bônus", "Hora extra"],
            row.GetProperty("movement").GetProperty("entries").EnumerateArray().Select(e => Text(e, "description")));
        var entry = row.GetProperty("movement").GetProperty("entries")[0];
        Assert.Equal(
            ("earning", 150.25m, true, true, false),
            (Text(entry, "type"), entry.GetProperty("amount").GetDecimal(), entry.GetProperty("inss").GetBoolean(),
                entry.GetProperty("irrf").GetBoolean(), entry.GetProperty("fgts").GetBoolean()));

        var february = await RowAsync(browser, await OpenAsync(browser, company, "02/2026"));
        Assert.Equal(2, february.GetProperty("movement").GetProperty("dependents").GetInt32());
        Assert.Empty(february.GetProperty("movement").GetProperty("entries").EnumerateArray());
        Assert.Empty(Codes(february, "warnings"));

        Assert.Equal(2L, await ScalarAsync(app, "SELECT count(*) FROM payroll.movement_changes"));
        Assert.Equal(1L, await ScalarAsync(app,
            "SELECT count(*) FROM payroll.movement_changes WHERE before_dependents IS NULL AND author_id IS NOT NULL"));
        Assert.Equal(1L, await ScalarAsync(app,
            "SELECT count(*) FROM payroll.movement_change_entries WHERE before_change"));
        Assert.Equal(3L, await ScalarAsync(app,
            "SELECT count(*) FROM payroll.movement_change_entries WHERE NOT before_change"));
    }

    [Fact]
    public async Task OBancoRecusaAlterarOuApagarOHistorico()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        var employee = await HireAsync(browser, company, "Ana", "12345678909", "2025-03-10");
        var run = await OpenAsync(browser, company, "01/2026");
        await browser.PutAsync($"{Runs}/{run}/movements/{employee}", Movement(dependents: 1));

        await Assert.ThrowsAsync<PostgresException>(() => PostgreSql.ExecuteAsync(
            app.ConnectionString, "UPDATE payroll.movement_changes SET after_dependents = 9"));
        await Assert.ThrowsAsync<PostgresException>(() => PostgreSql.ExecuteAsync(
            app.ConnectionString, "DELETE FROM payroll.movement_changes"));
    }

    [Fact]
    public async Task RecusaEntradaInvalidaComCodigo()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        var employee = await HireAsync(browser, company, "Ana", "12345678909", "2025-03-10");
        var later = await HireAsync(browser, company, "Bia", "52998224725", "2026-02-01");
        var run = await OpenAsync(browser, company, "01/2026");
        var path = $"{Runs}/{run}/movements/{employee}";

        async Task Refused(string url, object body, HttpStatusCode status, string code)
        {
            var response = await browser.PutAsync(url, body);
            Assert.Equal((status, code), (response.StatusCode, await CodeAsync(response)));
        }

        await Refused(path, new { offPayroll = false, entries = Array.Empty<object>() },
            HttpStatusCode.BadRequest, "payroll.movement.dependents_invalid");
        await Refused(path,
            Movement(entries: [new { description = "x", type = "earning", amount = 1m, inss = true, irrf = true }]),
            HttpStatusCode.BadRequest, "payroll.movement.entry.incidences_required");
        await Refused(path,
            Movement(entries: [new { description = "x", type = "1", amount = 1m, inss = true, irrf = true, fgts = true }]),
            HttpStatusCode.BadRequest, "payroll.movement.entry.type_invalid");
        await Refused($"{Runs}/{run}/movements/{later}", Movement(),
            HttpStatusCode.NotFound, "payroll.employment_not_in_run");
        await Refused($"{Runs}/{run}/movements/{Guid.NewGuid()}", Movement(),
            HttpStatusCode.NotFound, "employee.not_found");
        await Refused($"{Runs}/{Guid.NewGuid()}/movements/{employee}", Movement(),
            HttpStatusCode.NotFound, "payroll.run.not_found");

        var badMonth = await browser.PostAsync(Runs, Run(company, "13/2026"));
        Assert.Equal(HttpStatusCode.BadRequest, badMonth.StatusCode);
        var noCompany = await browser.PostAsync(Runs, Run(Guid.NewGuid(), "01/2026"));
        Assert.Equal(HttpStatusCode.NotFound, noCompany.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await browser.GetAsync($"{Runs}?companyId={Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task MostraOSalarioEOCargoVigentesNaCompetenciaDaFolha()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        var employee = await HireAsync(browser, company, "Ana", "12345678909", "2025-03-10");
        var history = await Browser.JsonAsync(await browser.GetAsync($"/employees/{employee}/salary-history"));
        var raise = await browser.PostAsync($"/employees/{employee}/salary-changes", new
        {
            effectiveFrom = "02/2026",
            baseSalary = 4000m,
            jobTitle = "Analista",
            version = Text(history, "version")
        });
        Assert.Equal(HttpStatusCode.OK, raise.StatusCode);

        foreach (var (competence, salary, title) in new[]
        {
            ("01/2026", 3000m, "Auxiliar"), ("02/2026", 4000m, "Analista")
        })
        {
            var run = await OpenAsync(browser, company, competence);
            var listed = (await RowAsync(browser, run)).GetProperty("employment");
            var saved = (await Browser.JsonAsync(await browser.PutAsync(
                $"{Runs}/{run}/movements/{employee}", Movement()))).GetProperty("employment");

            foreach (var shown in new[] { listed, saved })
            {
                Assert.Equal(
                    (salary, title), (shown.GetProperty("baseSalary").GetDecimal(), Text(shown, "jobTitle")));
            }
        }
    }

    [Fact]
    public async Task AvisaPorCodigoAoAbrirEListarAFolha()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");

        var created = await Browser.JsonAsync(await browser.PostAsync(
            Runs, new { companyId = company, competence = "02/2026", paymentMonth = "01/2026" }));
        var listed = (await Browser.JsonAsync(await browser.GetAsync($"{Runs}?companyId={company}")))
            .GetProperty("items")[0];

        Assert.Equal(["payroll.payment_before_competence"], Codes(created, "warnings"));
        Assert.Equal(["payroll.payment_before_competence"], Codes(listed, "warnings"));
    }

    [Fact]
    public async Task ExigePermissaoEEscopoPorEmpresa()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var allowed = await CompanyAsync(master, "12ABC34501DE35");
        var forbidden = await CompanyAsync(master, "11222333000181");
        var outside = await HireAsync(master, forbidden, "Ana", "12345678909", "2025-03-10");
        var inside = await OpenAsync(master, allowed, "01/2026");
        var hidden = await OpenAsync(master, forbidden, "01/2026");
        var scope = CompanyScope.Specific([CompanyId.From(allowed).Value]).Value;
        await AddUserAsync(app, "leitor", scope, PermissionCatalog.PayrollRunsView);
        await AddUserAsync(app, "editor", scope, PermissionCatalog.PayrollRunsEdit);
        var reader = app.NewBrowser();
        await reader.LoginAsync("leitor");
        var editor = app.NewBrowser();
        await editor.LoginAsync("editor");

        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync($"{Runs}/{inside}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Runs}/{hidden}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync($"{Runs}?companyId={forbidden}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync(Runs, Run(allowed, "02/2026"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await editor.GetAsync($"{Runs}/{inside}")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await editor.PostAsync(Runs, Run(allowed, "02/2026"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await editor.PostAsync(Runs, Run(forbidden, "02/2026"))).StatusCode);
        var refused = await editor.PutAsync($"{Runs}/{hidden}/movements/{outside}", Movement());
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
    }

    private static object Run(Guid companyId, string competence) =>
        new { companyId, competence, paymentMonth = competence };

    private static object Movement(int dependents = 0, string? version = null, params object[] entries) =>
        new { dependents, offPayroll = false, entries, version };

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();

    private static List<string?> Codes(JsonElement row, string name) =>
        row.GetProperty(name).EnumerateArray().Select(item => Text(item, "code")).ToList();

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        Text(await Browser.JsonAsync(response), "code");

    private static async Task<Guid> CompanyAsync(Browser browser, string cnpj) =>
        (await Browser.JsonAsync(await browser.PostAsync("/companies", new { legalName = "Empresa Fictícia", cnpj })))
        .GetProperty("id").GetGuid();

    private static async Task<Guid> HireAsync(
        Browser browser, Guid companyId, string name, string cpf, string admissionDate) =>
        (await Browser.JsonAsync(await browser.PostAsync("/employees", new
        {
            companyId,
            name,
            cpf,
            admissionDate,
            baseSalary = 3000m,
            jobTitle = "Auxiliar"
        }))).GetProperty("id").GetGuid();

    private static async Task<Guid> OpenAsync(Browser browser, Guid company, string competence) =>
        (await Browser.JsonAsync(await browser.PostAsync(Runs, Run(company, competence)))).GetProperty("id").GetGuid();

    private static async Task<JsonElement> RowAsync(Browser browser, Guid run) =>
        (await Browser.JsonAsync(await browser.GetAsync($"{Runs}/{run}"))).GetProperty("items")[0];

    private static async Task<long> ScalarAsync(ApiApp app, string sql)
    {
        await using var connection = new NpgsqlConnection(app.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    // Ainda não há endpoint de usuários: o segundo usuário é gravado direto.
    private static async Task AddUserAsync(
        ApiApp app, string userName, CompanyScope scopeOfUser, params Permission[] permissions)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var officeId = (await scope.ServiceProvider.GetRequiredService<IOfficeDirectory>().FindOfficeIdAsync(default))!.Value;
        var role = Role.CreateCustom(officeId, userName, permissions).Value;
        var user = User.Create(officeId, userName, userName, role, scopeOfUser).Value;
        Assert.True(user.ChangePassword(
            scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(ApiApp.Password)).IsSuccess);
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<IdentityDbContext>>();
        await using var context = new IdentityDbContext(options, new Tenant(officeId));
        context.AddRange(role, user);
        await context.SaveChangesAsync();
    }

    private sealed record Tenant(OfficeId? OfficeId) : ITenantContext;
}
