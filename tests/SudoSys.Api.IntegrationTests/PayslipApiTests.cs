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
public sealed class PayslipApiTests(PostgreSql database)
{
    private const string Path = "/payslips/preview";

    [Fact]
    public async Task SimulaOHoleriteComMemoriaEFontesDasTabelas()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, employeeId) = await HireAsync(browser, "12ABC34501DE35", "12345678909", "2025-03-10", 6000m);

        var response = await browser.PostAsync(Path, Request(employeeId));
        var payslip = await Browser.JsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Pessoa de Teste", payslip.GetProperty("employee").GetProperty("name").GetString());
        Assert.Equal("Empresa Fictícia", payslip.GetProperty("company").GetProperty("legalName").GetString());
        Assert.Equal(
            [("salary", "earning", 6000m), ("inss", "deduction", 641.51m), ("irrf", "deduction", 385.10m)],
            payslip.GetProperty("lines").EnumerateArray().Select(line => (
                line.GetProperty("code").GetString()!,
                line.GetProperty("type").GetString()!,
                line.GetProperty("amount").GetDecimal())));
        var totals = payslip.GetProperty("totals");
        Assert.Equal(6000m, totals.GetProperty("earnings").GetDecimal());
        Assert.Equal(1026.61m, totals.GetProperty("deductions").GetDecimal());
        Assert.Equal(4973.39m, totals.GetProperty("net").GetDecimal());
        Assert.Equal(480m, payslip.GetProperty("fgts").GetProperty("amount").GetDecimal());

        var inss = Memory(payslip, "inss");
        Assert.Equal("InssBand", inss[0].GetProperty("kind").GetString());
        Assert.Equal(121.575m, inss[0].GetProperty("value").GetDecimal());
        Assert.Equal("InssTotal", inss[^1].GetProperty("kind").GetString());
        Assert.NotEmpty(Memory(payslip, "irrf"));
        Assert.NotEmpty(Memory(payslip, "fgts"));

        var tables = payslip.GetProperty("tables").EnumerateArray().ToList();
        Assert.Equal(3, tables.Count);
        Assert.Equal("01/2026", tables[0].GetProperty("effectiveFrom").GetString());
        Assert.Contains("nº 13", tables[0].GetProperty("source").GetString(), StringComparison.Ordinal);
        Assert.All(tables, table => Assert.False(table.GetProperty("officiallyVerified").GetBoolean()));
    }

    [Fact]
    public async Task DevolveAvisosSemBloquear()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, employeeId) = await HireAsync(browser, "12ABC34501DE35", "12345678909", "2025-03-10", 6000m);

        var response = await browser.PostAsync(
            Path, new { employeeId, competence = "02/2027", paymentMonth = "01/2027", dependents = 0 });
        var warnings = (await Browser.JsonAsync(response)).GetProperty("warnings").EnumerateArray().ToList();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            ["payroll.table_from_previous_year", "payroll.table_from_previous_year", "payroll.payment_before_competence"],
            warnings.Select(warning => warning.GetProperty("code").GetString()));
        Assert.Equal("inss", warnings[0].GetProperty("tax").GetString());
        Assert.Equal("01/2026", warnings[0].GetProperty("tableEffectiveFrom").GetString());
    }

    [Theory]
    [InlineData("1/2026", "01/2026", 0, HttpStatusCode.BadRequest, "competencia.invalid")]
    [InlineData("01/2026", "2026-01", 0, HttpStatusCode.BadRequest, "payroll.payment_month_invalid")]
    [InlineData("01/2026", "01/2026", 100, HttpStatusCode.BadRequest, "payroll.dependents_invalid")]
    [InlineData("02/2025", "02/2025", 0, HttpStatusCode.UnprocessableEntity, "payroll.competence_before_admission")]
    [InlineData("03/2025", "03/2025", 0, HttpStatusCode.UnprocessableEntity, "payroll.admission_proration_not_implemented")]
    [InlineData("04/2025", "04/2025", 0, HttpStatusCode.UnprocessableEntity, "payroll.irrf_table_not_found")]
    public async Task RecusaComCodigoEMensagem(
        string competence, string paymentMonth, int dependents, HttpStatusCode status, string code)
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, employeeId) = await HireAsync(browser, "12ABC34501DE35", "12345678909", "2025-03-10", 6000m);

        var response = await browser.PostAsync(Path, new { employeeId, competence, paymentMonth, dependents });

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await Browser.JsonAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task EmpregadoInexistenteOuCorpoInvalido()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();

        var missing = await browser.PostAsync(Path, Request(Guid.NewGuid()));
        var badBody = await browser.PostAsync(Path, new { employeeId = "x", dependents = "muitos" });

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badBody.StatusCode);
    }

    [Fact]
    public async Task ExigeAPermissaoDeVerHolerite()
    {
        await using var app = await ApiApp.StartAsync(database);
        await app.NewBrowser().SetUpAsync();
        await AddUserAsync(app, "leitor", CompanyScope.All(), PermissionCatalog.RegistryEmployeesView);
        var browser = app.NewBrowser();
        await browser.LoginAsync("leitor");

        var response = await browser.PostAsync(Path, Request(Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task EmpregadoForaDoEscopoPorEmpresaNaoExiste()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var (allowed, inside) = await HireAsync(master, "12ABC34501DE35", "12345678909", "2025-03-10", 6000m);
        var (_, outside) = await HireAsync(master, "11222333000181", "52998224725", "2025-03-10", 6000m);
        await AddUserAsync(
            app, "restrito", CompanyScope.Specific([CompanyId.From(allowed).Value]).Value,
            PermissionCatalog.PayrollPayslipsView);
        var browser = app.NewBrowser();
        await browser.LoginAsync("restrito");

        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync(Path, Request(inside))).StatusCode);
        var refused = await browser.PostAsync(Path, Request(outside));
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal("employee.not_found", (await Browser.JsonAsync(refused)).GetProperty("code").GetString());
    }

    private static object Request(Guid employeeId) =>
        new { employeeId, competence = "01/2026", paymentMonth = "01/2026", dependents = 0 };

    private static List<JsonElement> Memory(JsonElement payslip, string tax) => payslip.GetProperty("memory")
        .EnumerateArray().Single(item => item.GetProperty("tax").GetString() == tax)
        .GetProperty("steps").EnumerateArray().ToList();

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
