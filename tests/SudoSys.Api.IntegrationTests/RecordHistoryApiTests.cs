using System.Net;
using System.Text.Json;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class RecordHistoryApiTests(PostgreSql database)
{
    [Fact]
    public async Task JuntaCadastroCorrecoesEDesligamentoPorEmpresaEPorEmpregado()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (company, employee) = await TerminationTests.HireAsync(browser, "2026-03-16");
        var id = employee.GetProperty("id").GetGuid();
        var history = await Browser.JsonAsync(await browser.PostAsync($"/employees/{id}/salary-changes", new
        {
            effectiveFrom = "03/2026", baseSalary = 3100m, jobTitle = "Auxiliar", reason = "Digitação",
            version = employee.GetProperty("version").GetString()
        }));
        (await browser.PutAsync($"/employees/{id}/termination", new
        {
            terminationDate = "2026-08-14", reason = "Pedido", version = history.GetProperty("version").GetString()
        })).EnsureSuccessStatusCode();
        var other = await Browser.JsonAsync(await browser.PostAsync(
            "/companies", new { legalName = "Empresa Dois", cnpj = "11222333000181" }));

        var byEmployee = await Browser.JsonAsync(await browser.GetAsync($"/employees/{id}/history"));
        var byCompany = await Browser.JsonAsync(await browser.GetAsync($"/companies/{company}/history?pageSize=200"));
        var page = await Browser.JsonAsync(await browser.GetAsync($"/companies/{company}/history?page=2&pageSize=4"));
        var alone = await Browser.JsonAsync(
            await browser.GetAsync($"/companies/{other.GetProperty("id").GetGuid()}/history"));

        Assert.Equal(
            [
                "employment:admissionDate", "employment:personId", "person:cpf", "person:name",
                "salary:baseSalary", "salary:reason", "termination:terminationDate", "termination:terminationReason"
            ],
            Fields(byEmployee));
        Assert.Equal(8, byEmployee.GetProperty("total").GetInt32());
        // Da mais recente à mais antiga.
        var first = byEmployee.GetProperty("items")[0];
        Assert.Equal("termination", first.GetProperty("recordType").GetString());
        Assert.Equal(TimeSpan.Zero, first.GetProperty("changedAt").GetDateTimeOffset().Offset);
        Assert.NotEqual(Guid.Empty, first.GetProperty("changedBy").GetGuid());
        var salary = byEmployee.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("field").GetString() == "baseSalary");
        Assert.Equal(
            ("3000.00", "3100.00"),
            (salary.GetProperty("before").GetString(), salary.GetProperty("after").GetString()));

        Assert.Equal(10, byCompany.GetProperty("total").GetInt32());
        Assert.Contains("company:legalName", Fields(byCompany));
        Assert.Equal((10, 2, 4), (
            page.GetProperty("total").GetInt32(), page.GetProperty("page").GetInt32(),
            page.GetProperty("items").GetArrayLength()));
        Assert.Equal(["company:cnpj", "company:legalName"], Fields(alone));
    }

    [Fact]
    public async Task RecusaRegistroInexistentePaginaInvalidaESemLogin()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (company, _) = await TerminationTests.HireAsync(browser, "2026-03-16");

        var unknownCompany = await browser.GetAsync($"/companies/{Guid.NewGuid()}/history");
        var unknownEmployee = await browser.GetAsync($"/employees/{Guid.NewGuid()}/history");
        var invalid = await browser.GetAsync($"/companies/{company}/history?pageSize=201");
        var anonymous = await app.NewBrowser().GetAsync($"/companies/{company}/history");

        Assert.Equal(HttpStatusCode.NotFound, unknownCompany.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownEmployee.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task ExigeAsPermissoesERespeitaOAlcancePorEmpresa()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var (company, employee) = await TerminationTests.HireAsync(master, "2026-03-16");
        var id = employee.GetProperty("id").GetGuid();
        var other = (await Browser.JsonAsync(await master.PostAsync(
            "/companies", new { legalName = "Empresa Dois", cnpj = "11222333000181" }))).GetProperty("id").GetGuid();
        var elsewhere = (await Browser.JsonAsync(await master.PostAsync("/employees", new
        {
            companyId = other, name = "Pessoa de Teste", cpf = "12345678909", admissionDate = "2026-04-01",
            baseSalary = 4000m, jobTitle = "Analista"
        }))).GetProperty("id").GetGuid();
        var scope = CompanyScope.Specific([CompanyId.From(company).Value]).Value;
        await SalaryHistoryApiTests.AddUserAsync(
            app, "auditor", scope, PermissionCatalog.RegistryHistoryView,
            PermissionCatalog.RegistryCompaniesView, PermissionCatalog.RegistryEmployeesView);
        await SalaryHistoryApiTests.AddUserAsync(
            app, "semtrilha", scope, PermissionCatalog.RegistryCompaniesView, PermissionCatalog.RegistryEmployeesView);
        await SalaryHistoryApiTests.AddUserAsync(app, "soaudit", scope, PermissionCatalog.RegistryHistoryView);

        var auditor = app.NewBrowser();
        await auditor.LoginAsync("auditor");
        var mine = await Browser.JsonAsync(await auditor.GetAsync($"/companies/{company}/history?pageSize=200"));
        Assert.Equal(HttpStatusCode.OK, (await auditor.GetAsync($"/employees/{id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await auditor.GetAsync($"/companies/{other}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await auditor.GetAsync($"/employees/{elsewhere}/history")).StatusCode);
        // A pessoa é a mesma nas duas empresas, mas o vínculo de fora não aparece.
        Assert.DoesNotContain(mine.GetProperty("items").EnumerateArray(), item =>
            item.GetProperty("recordId").GetGuid() == elsewhere
            || item.GetProperty("after").GetString() == "2026-04-01");
        foreach (var userName in new[] { "semtrilha", "soaudit" })
        {
            var browser = app.NewBrowser();
            await browser.LoginAsync(userName);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync($"/companies/{company}/history")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync($"/employees/{id}/history")).StatusCode);
        }
    }

    private static string[] Fields(JsonElement page) =>
    [
        .. page.GetProperty("items").EnumerateArray()
            .Select(item => $"{item.GetProperty("recordType").GetString()}:{item.GetProperty("field").GetString()}")
            .Distinct().Order(StringComparer.Ordinal)
    ];
}
