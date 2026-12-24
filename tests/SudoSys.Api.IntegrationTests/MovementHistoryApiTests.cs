using System.Net;
using System.Text.Json;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class MovementHistoryApiTests(PostgreSql database)
{
    [Fact]
    public async Task ConsultaAntesEDepoisDoMovimentoPorEmpresaEPorEmpregado()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (company, employee) = await TerminationTests.HireAsync(browser, "2025-03-10");
        var id = employee.GetProperty("id").GetGuid();
        var run = (await Browser.JsonAsync(await browser.PostAsync(
            "/payroll/runs", new { companyId = company, competence = "01/2026", paymentMonth = "01/2026" })))
            .GetProperty("id").GetGuid();
        var path = $"/payroll/runs/{run}/movements/{id}";
        var bonus = new { description = "Bônus", type = "earning", amount = 150.25m, inss = true, irrf = true, fgts = false };
        var first = await Browser.JsonAsync(await browser.PutAsync(
            path, new { dependents = 2, offPayroll = false, entries = new[] { bonus } }));
        (await browser.PutAsync(path, new
        {
            dependents = 1, offPayroll = false, entries = Array.Empty<object>(),
            version = first.GetProperty("movement").GetProperty("version").GetString()
        })).EnsureSuccessStatusCode();

        var byEmployee = await Browser.JsonAsync(await browser.GetAsync($"/employees/{id}/movement-history"));
        var byCompany = await Browser.JsonAsync(
            await browser.GetAsync($"/companies/{company}/movement-history?page=2&pageSize=1"));

        Assert.Equal(2, byEmployee.GetProperty("total").GetInt32());
        var latest = byEmployee.GetProperty("items")[0];
        Assert.Equal(
            (run, id, company, "01/2026"),
            (latest.GetProperty("runId").GetGuid(), latest.GetProperty("employmentId").GetGuid(),
                latest.GetProperty("companyId").GetGuid(), latest.GetProperty("competence").GetString()));
        Assert.NotEqual(Guid.Empty, latest.GetProperty("changedBy").GetGuid());
        Assert.Equal(TimeSpan.Zero, latest.GetProperty("changedAt").GetDateTimeOffset().Offset);
        Assert.Equal((2, 1), (Dependents(latest, "before"), Dependents(latest, "after")));
        var entry = latest.GetProperty("before").GetProperty("entries")[0];
        Assert.Equal(
            ("Bônus", "earning", 150.25m),
            (entry.GetProperty("description").GetString(), entry.GetProperty("type").GetString(),
                entry.GetProperty("amount").GetDecimal()));
        Assert.Empty(latest.GetProperty("after").GetProperty("entries").EnumerateArray());
        Assert.Equal(2, byCompany.GetProperty("total").GetInt32());
        // A primeira gravação não tem antes.
        Assert.Equal(JsonValueKind.Null, byCompany.GetProperty("items")[0].GetProperty("before").ValueKind);
    }

    [Fact]
    public async Task ExigePermissaoDeTrilhaERespeitaOAlcance()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var (company, employee) = await TerminationTests.HireAsync(master, "2025-03-10");
        var id = employee.GetProperty("id").GetGuid();
        var other = (await Browser.JsonAsync(await master.PostAsync(
            "/companies", new { legalName = "Empresa Dois", cnpj = "11222333000181" }))).GetProperty("id").GetGuid();
        var scope = CompanyScope.Specific([CompanyId.From(other).Value]).Value;
        await SalaryHistoryApiTests.AddUserAsync(
            app, "auditor", scope, PermissionCatalog.PayrollHistoryView, PermissionCatalog.PayrollRunsView);
        await SalaryHistoryApiTests.AddUserAsync(app, "semtrilha", scope, PermissionCatalog.PayrollRunsView);
        var auditor = app.NewBrowser();
        await auditor.LoginAsync("auditor");
        var plain = app.NewBrowser();
        await plain.LoginAsync("semtrilha");

        Assert.Equal(HttpStatusCode.OK, (await auditor.GetAsync($"/companies/{other}/movement-history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await auditor.GetAsync($"/companies/{company}/movement-history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await auditor.GetAsync($"/employees/{id}/movement-history")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await plain.GetAsync($"/companies/{other}/movement-history")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await master.GetAsync($"/employees/{id}/movement-history?pageSize=0")).StatusCode);
    }

    private static int Dependents(JsonElement change, string side) =>
        change.GetProperty(side).GetProperty("dependents").GetInt32();
}
