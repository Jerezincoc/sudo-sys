using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class SalaryHistoryApiTests(PostgreSql database)
{
    [Fact]
    public async Task RegistraConsultaECorrigeOHistorico()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, id) = await HireAsync(browser, "12ABC34501DE35", "12345678909", "2025-03-10", 6000m);
        var history = await HistoryAsync(browser, id);
        var first = Assert.Single(history.GetProperty("items").EnumerateArray());
        Assert.Equal("03/2025", first.GetProperty("effectiveFrom").GetString());
        Assert.NotEqual(Guid.Empty, first.GetProperty("createdBy").GetGuid());

        var raise = new
        {
            effectiveFrom = "01/2026",
            baseSalary = 7000m,
            jobTitle = "Analista",
            reason = "Promoção",
            version = history.GetProperty("version").GetString()
        };
        var response = await browser.PostAsync(Changes(id), raise);
        var changed = await Browser.JsonAsync(response);
        var stale = await browser.PostAsync(Changes(id), raise);
        var corrected = await browser.PostAsync(Changes(id), new
        {
            effectiveFrom = "01/2026",
            baseSalary = 7100m,
            jobTitle = "Analista",
            version = changed.GetProperty("version").GetString()
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        var items = (await HistoryAsync(browser, id)).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(
            [("01/2026", 7100m, "Analista", "Promoção"), ("03/2025", 6000m, "Auxiliar", null)],
            items.Select(item => (
                item.GetProperty("effectiveFrom").GetString()!, item.GetProperty("baseSalary").GetDecimal(),
                item.GetProperty("jobTitle").GetString()!, item.GetProperty("reason").GetString())));
    }

    [Theory]
    [InlineData("02/2025", 7000, "salary.effective_before_admission")]
    [InlineData("2026-01", 7000, "competencia.invalid")]
    [InlineData(null, 7000, "competencia.invalid")]
    [InlineData("01/2026", 0, "employment.base_salary.invalid")]
    public async Task RecusaMudancaInvalida(string? effectiveFrom, int baseSalary, string code)
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, id) = await HireAsync(browser, "12ABC34501DE35", "12345678909", "2025-03-10", 6000m);
        var version = (await HistoryAsync(browser, id)).GetProperty("version").GetString();

        var response = await browser.PostAsync(
            Changes(id), new { effectiveFrom, baseSalary, jobTitle = "Analista", version });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(code, (await Browser.JsonAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task PutRegistraNoMesCorrenteEAListaMostraOValorDeHoje()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, id) = await HireAsync(browser, "12ABC34501DE35", "12345678909", "2025-03-10", 6000m);
        var thisMonth = CurrentMonth(app);

        var same = await PutAsync(browser, id, 6000m, "Auxiliar");
        Assert.Single((await HistoryAsync(browser, id)).GetProperty("items").EnumerateArray());
        var raised = await PutAsync(browser, id, 6500m, "Auxiliar");
        var future = await PutAsync(browser, id, 9000m, "Gerente", effectiveFrom: thisMonth.Next().ToString());

        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(HttpStatusCode.OK, raised.StatusCode);
        Assert.Equal(HttpStatusCode.OK, future.StatusCode);
        // O valor agendado ainda não é o de hoje.
        Assert.Equal(6500m, (await Browser.JsonAsync(future)).GetProperty("baseSalary").GetDecimal());
        var listed = (await Browser.JsonAsync(await browser.GetAsync("/employees"))).GetProperty("items")[0];
        Assert.Equal(6500m, listed.GetProperty("baseSalary").GetDecimal());
        Assert.Equal("Auxiliar", listed.GetProperty("jobTitle").GetString());
        Assert.Equal(
            [thisMonth.Next().ToString(), thisMonth.ToString(), "03/2025"],
            (await HistoryAsync(browser, id)).GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("effectiveFrom").GetString()));
    }

    [Fact]
    public async Task PutComVigenciaComparaComOValorVigenteNela()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, id) = await HireAsync(browser, "12ABC34501DE35", "12345678909", "2025-03-10", 6000m);
        var next = CurrentMonth(app).Next();
        await PutAsync(browser, id, 9000m, "Gerente", effectiveFrom: next.ToString());

        // Os valores são os de hoje, mas não os do mês agendado: cancela o aumento.
        var cancelled = await PutAsync(browser, id, 6000m, "Auxiliar", effectiveFrom: next.ToString());
        // Iguais aos vigentes na vigência pedida: não cria registro redundante.
        var redundant = await PutAsync(browser, id, 6000m, "Auxiliar", effectiveFrom: "01/2026");
        var tooEarly = await PutAsync(browser, id, 6000m, "Auxiliar", effectiveFrom: "02/2025");

        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Equal(HttpStatusCode.OK, redundant.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooEarly.StatusCode);
        Assert.Equal(
            [(next.ToString(), 6000m, "Auxiliar"), ("03/2025", 6000m, "Auxiliar")],
            (await HistoryAsync(browser, id)).GetProperty("items").EnumerateArray().Select(item => (
                item.GetProperty("effectiveFrom").GetString()!, item.GetProperty("baseSalary").GetDecimal(),
                item.GetProperty("jobTitle").GetString()!)));
    }

    [Fact]
    public async Task PutComAdmissaoFuturaRegistraNaAdmissao()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var admission = CurrentMonth(app).Next().Next();
        var date = string.Create(CultureInfo.InvariantCulture, $"{admission.Year:0000}-{admission.Month:00}-01");
        var (_, id) = await HireAsync(browser, "12ABC34501DE35", "12345678909", date, 6000m);

        var response = await PutAsync(browser, id, 6500m, "Auxiliar", admissionDate: date);

        Assert.Equal(6500m, (await Browser.JsonAsync(response)).GetProperty("baseSalary").GetDecimal());
        var item = Assert.Single((await HistoryAsync(browser, id)).GetProperty("items").EnumerateArray());
        Assert.Equal(admission.ToString(), item.GetProperty("effectiveFrom").GetString());
    }

    [Fact]
    public async Task AdmissaoNaoUltrapassaOHistorico()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, id) = await HireAsync(browser, "12ABC34501DE35", "12345678909", "2025-03-10", 6000m);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(browser, id, 6500m, "Auxiliar")).StatusCode);

        var response = await PutAsync(browser, id, 6500m, "Auxiliar", admissionDate: "2099-01-01");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            "salary.admission_conflicts_with_history",
            (await Browser.JsonAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task ExigePermissaoERespeitaOEscopoPorEmpresa()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var (allowed, inside) = await HireAsync(master, "12ABC34501DE35", "12345678909", "2025-03-10", 6000m);
        var (_, outside) = await HireAsync(master, "11222333000181", "52998224725", "2025-03-10", 6000m);
        await AddUserAsync(app, "leitor", CompanyScope.All(), PermissionCatalog.RegistryCompaniesView);
        await AddUserAsync(
            app, "consulta", CompanyScope.Specific([CompanyId.From(allowed).Value]).Value,
            PermissionCatalog.RegistryEmployeesView);
        await AddUserAsync(
            app, "restrito", CompanyScope.Specific([CompanyId.From(allowed).Value]).Value,
            PermissionCatalog.RegistryEmployeesEdit);
        var body = new { effectiveFrom = "01/2026", baseSalary = 7000m, jobTitle = "Analista", version = "x" };

        var reader = app.NewBrowser();
        await reader.LoginAsync("leitor");
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync(History(inside))).StatusCode);
        var viewer = app.NewBrowser();
        await viewer.LoginAsync("consulta");
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync(History(inside))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync(History(outside))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(Changes(inside), body)).StatusCode);
        var editor = app.NewBrowser();
        await editor.LoginAsync("restrito");
        Assert.Equal(HttpStatusCode.NotFound, (await editor.PostAsync(Changes(outside), body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await editor.PostAsync(Changes(inside), body)).StatusCode);
    }

    [Fact]
    public async Task OHoleriteUsaSalarioECargoDaCompetencia()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, id) = await HireAsync(browser, "12ABC34501DE35", "12345678909", "2025-03-10", 5000m);
        var version = (await HistoryAsync(browser, id)).GetProperty("version").GetString();
        var changed = await browser.PostAsync(
            Changes(id), new { effectiveFrom = "02/2026", baseSalary = 6000m, jobTitle = "Analista", version });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        async Task<(decimal, string?)> PreviewAsync(string competence)
        {
            using var response = await browser.PostAsync(
                "/payslips/preview", new { employeeId = id, competence, paymentMonth = competence, dependents = 0 });
            var payslip = await Browser.JsonAsync(response);
            return (
                payslip.GetProperty("totals").GetProperty("earnings").GetDecimal(),
                payslip.GetProperty("employee").GetProperty("jobTitle").GetString());
        }

        Assert.Equal((5000m, "Auxiliar"), await PreviewAsync("01/2026"));
        Assert.Equal((6000m, "Analista"), await PreviewAsync("02/2026"));
    }

    private static string History(Guid id) => $"/employees/{id}/salary-history";

    private static string Changes(Guid id) => $"/employees/{id}/salary-changes";

    private static async Task<JsonElement> HistoryAsync(Browser browser, Guid id)
    {
        using var response = await browser.GetAsync(History(id));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await Browser.JsonAsync(response);
    }

    private static Competencia CurrentMonth(ApiApp app)
    {
        var today = TimeZoneInfo.ConvertTime(
            app.Time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"));
        return Competencia.Create(today.Year, today.Month).Value;
    }

    private static async Task<HttpResponseMessage> PutAsync(
        Browser browser, Guid id, decimal baseSalary, string jobTitle,
        string admissionDate = "2025-03-10", string? effectiveFrom = null)
    {
        var version = (await HistoryAsync(browser, id)).GetProperty("version").GetString();
        return await browser.PutAsync($"/employees/{id}", new
        {
            name = "Pessoa de Teste",
            cpf = "12345678909",
            admissionDate,
            baseSalary,
            jobTitle,
            effectiveFrom,
            version
        });
    }

    private static async Task<(Guid Company, Guid Employee)> HireAsync(
        Browser browser, string cnpj, string cpf, string admissionDate, decimal baseSalary)
    {
        var company = await Browser.JsonAsync(
            await browser.PostAsync("/companies", new { legalName = "Empresa Fictícia", cnpj }));
        var companyId = company.GetProperty("id").GetGuid();
        var employee = await Browser.JsonAsync(await browser.PostAsync("/employees", new
        {
            companyId,
            name = "Pessoa de Teste",
            cpf,
            admissionDate,
            baseSalary,
            jobTitle = "Auxiliar"
        }));
        return (companyId, employee.GetProperty("id").GetGuid());
    }

    // Ainda não há endpoint de usuários: o segundo usuário é gravado direto.
    internal static async Task AddUserAsync(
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
