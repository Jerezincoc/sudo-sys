using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class RegistryApiTests(PostgreSql database)
{
    [Fact]
    public async Task CompaniesAndEmployeesCanBeListedCreatedAndEdited()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();

        var created = await browser.PostAsync("/companies", new { legalName = "Empresa Fictícia", cnpj = "12.ABC.345/01DE-35" });
        var company = await Browser.JsonAsync(created);
        var companyId = company.GetProperty("id").GetGuid();
        var renamed = await browser.PutAsync($"/companies/{companyId}", new
        {
            legalName = "Empresa Renomeada",
            cnpj = "12ABC34501DE35",
            version = company.GetProperty("version").GetString()
        });
        var hired = await browser.PostAsync("/employees", new
        {
            companyId,
            name = "Pessoa de Teste",
            cpf = "123.456.789-09",
            admissionDate = "2026-03-02",
            baseSalary = 2500.50m,
            jobTitle = "Auxiliar"
        });
        var employee = await Browser.JsonAsync(hired);
        var edit = new
        {
            name = "Pessoa de Teste",
            cpf = "12345678909",
            admissionDate = "2026-03-02",
            baseSalary = 3000m,
            jobTitle = "Analista",
            version = employee.GetProperty("version").GetString()
        };
        var promoted = await browser.PutAsync($"/employees/{employee.GetProperty("id").GetGuid()}", edit);
        var stale = await browser.PutAsync($"/employees/{employee.GetProperty("id").GetGuid()}", edit);
        var companies = await Browser.JsonAsync(await browser.GetAsync("/companies"));
        var employees = await Browser.JsonAsync(await browser.GetAsync($"/employees?companyId={companyId}&pageSize=10"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.Created, hired.StatusCode);
        Assert.Equal(HttpStatusCode.OK, promoted.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("Empresa Renomeada", companies.GetProperty("items")[0].GetProperty("legalName").GetString());
        Assert.Equal(1, employees.GetProperty("total").GetInt32());
        Assert.Equal(3000m, employees.GetProperty("items")[0].GetProperty("baseSalary").GetDecimal());
        Assert.Equal("12345678909", employees.GetProperty("items")[0].GetProperty("cpf").GetString());
    }

    [Fact]
    public async Task InvalidInputIsRefused()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();

        var badCnpj = await browser.PostAsync("/companies", new { legalName = "X", cnpj = "11222333000180" });
        var badPage = await browser.GetAsync("/companies?pageSize=1000");
        var missing = await browser.PutAsync($"/companies/{Guid.NewGuid()}", new { legalName = "X" });
        var badJson = await browser.PostAsync("/employees", new { baseSalary = "muito" });

        Assert.Equal(HttpStatusCode.BadRequest, badCnpj.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badPage.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badJson.StatusCode);
    }

    [Fact]
    public async Task UserWithoutPermissionGets403AndPermissionsAreReadOnEveryRequest()
    {
        await using var app = await ApiApp.StartAsync(database);
        await app.NewBrowser().SetUpAsync();
        var (officeId, roleId) = await AddUserWithoutPermissionsAsync(app, "leitor");
        var browser = app.NewBrowser();
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync("leitor")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/companies")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/employees")).StatusCode);
        var body = new { legalName = "X", cnpj = "12ABC34501DE35" };
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/companies", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PutAsync($"/companies/{Guid.NewGuid()}", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PostAsync("/employees", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.PutAsync($"/employees/{Guid.NewGuid()}", new { })).StatusCode);

        // Mesmo token: a permissão concedida no banco vale na requisição seguinte.
        await PostgreSql.ExecuteAsync(
            app.ConnectionString,
            $"UPDATE identity.roles SET permissions = '{{registry.companies.view}}' WHERE id = '{roleId.Value}'");
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/companies")).StatusCode);

        await PostgreSql.ExecuteAsync(
            app.ConnectionString,
            $"UPDATE identity.users SET status = 'Deactivated' WHERE office_id = '{officeId.Value}' AND user_name = 'leitor'");
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/companies")).StatusCode);
    }

    // Ainda não há endpoint de usuários: o segundo usuário é gravado direto.
    private static async Task<(OfficeId, RoleId)> AddUserWithoutPermissionsAsync(ApiApp app, string userName)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var officeId = (await scope.ServiceProvider.GetRequiredService<IOfficeDirectory>().FindOfficeIdAsync(default))!.Value;
        var role = Role.CreateCustom(officeId, "Sem permissão", []).Value;
        var user = User.Create(officeId, userName, "Leitor", role, CompanyScope.All()).Value;
        var changed = user.ChangePassword(
            scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(ApiApp.Password));
        Assert.True(changed.IsSuccess);
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<IdentityDbContext>>();
        await using var context = new IdentityDbContext(options, new Tenant(officeId));
        context.AddRange(role, user);
        await context.SaveChangesAsync();
        return (officeId, role.Id);
    }

    private sealed record Tenant(OfficeId? OfficeId) : ITenantContext;
}
