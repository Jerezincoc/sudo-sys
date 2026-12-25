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
public sealed class PayrollComparisonApiTests(PostgreSql database)
{
    private const string Runs = "/payroll/runs";

    [Fact]
    public async Task ComparaComAFolhaDoMesAnteriorPelosResultadosGravados()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        var ana = await HireAsync(browser, company, "Ana", "12345678909", "2025-03-10");
        var bia = await HireAsync(browser, company, "Bia", "52998224725", "2025-03-10");
        // Admitido no mês da folha atual: entrou.
        var caio = await HireAsync(browser, company, "Caio", "11144477735", "2026-01-01");
        var december = await OpenAsync(browser, company, "12/2025");
        var january = await OpenAsync(browser, company, "01/2026");

        await MoveAsync(browser, january, bia, offPayroll: true);
        await CalculateAsync(browser, december);
        await MoveAsync(browser, january, ana, dependents: 1, entries:
            new { description = "Hora extra", type = "earning", amount = 100m, inss = true, irrf = true, fgts = true });
        await CalculateAsync(browser, january);

        var result = await GetAsync(browser, january);

        var previous = result.GetProperty("previous");
        Assert.Equal(
            ("12/2025", december, "available"),
            (Text(previous, "competence"), previous.GetProperty("runId").GetGuid(), Text(previous, "status")));
        var items = result.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([ana, bia, caio], items.Select(Id));
        Assert.Equal(["stayed", "left", "entered"], items.Select(item => Text(item, "membership")));

        var first = items[0];
        Assert.True(first.GetProperty("changed").GetBoolean());
        Assert.True(first.GetProperty("dependentsChanged").GetBoolean());
        Assert.Equal(0, first.GetProperty("previous").GetProperty("dependents").GetInt32());
        Assert.Equal(1, first.GetProperty("current").GetProperty("dependents").GetInt32());
        Assert.Equal(0m, first.GetProperty("salaryDifference").GetProperty("amount").GetDecimal());
        var entry = Assert.Single(first.GetProperty("entries").EnumerateArray());
        Assert.Equal(("Hora extra", JsonValueKind.Null, 100m), (Text(entry, "description"),
            entry.GetProperty("before").ValueKind, entry.GetProperty("after").GetDecimal()));
        var net = first.GetProperty("netDifference");
        var was = first.GetProperty("previous").GetProperty("net").GetDecimal();
        var difference = first.GetProperty("current").GetProperty("net").GetDecimal() - was;
        Assert.Equal(difference, net.GetProperty("amount").GetDecimal());
        Assert.Equal(
            decimal.Round(difference / was * 100, 2, MidpointRounding.AwayFromZero),
            net.GetProperty("percent").GetDecimal());

        Assert.Equal("off_payroll", Text(items[1].GetProperty("current"), "state"));
        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("current").GetProperty("net").ValueKind);
        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("netDifference").ValueKind);
        Assert.Equal("absent", Text(items[2].GetProperty("previous"), "state"));

        // O movimento do mês anterior muda depois do cálculo: a tela precisa saber.
        await MoveAsync(browser, december, ana, dependents: 2);
        var stale = (await GetAsync(browser, january)).GetProperty("items")[0];
        Assert.Equal("outdated", Text(stale.GetProperty("previous"), "state"));
        Assert.Equal(0, stale.GetProperty("previous").GetProperty("dependents").GetInt32());
    }

    [Fact]
    public async Task MesAnteriorInexistenteOuNaoCalculadoEDitoENaoViraZero()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        await HireAsync(browser, company, "Ana", "12345678909", "2025-03-10");
        var january = await OpenAsync(browser, company, "01/2026");
        await CalculateAsync(browser, january);

        var missing = await GetAsync(browser, january);
        await OpenAsync(browser, company, "12/2025");
        var empty = await GetAsync(browser, january);

        Assert.Equal("missing", Text(missing.GetProperty("previous"), "status"));
        Assert.Equal(JsonValueKind.Null, missing.GetProperty("previous").GetProperty("runId").ValueKind);
        Assert.Empty(missing.GetProperty("items").EnumerateArray());
        Assert.Equal("not_calculated", Text(empty.GetProperty("previous"), "status"));
        var line = Assert.Single(empty.GetProperty("items").EnumerateArray());
        Assert.Equal("not_calculated", Text(line.GetProperty("previous"), "state"));
        Assert.Equal(JsonValueKind.Null, line.GetProperty("previous").GetProperty("net").ValueKind);
        Assert.Equal(JsonValueKind.Null, line.GetProperty("changed").ValueKind);
    }

    [Fact]
    public async Task AComparacaoExigeAPermissaoDaFolhaEOAlcance()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        var elsewhere = await CompanyAsync(browser, "11222333000181");
        var run = await OpenAsync(browser, company, "01/2026");
        await AddUserAsync(app, "semFolha", CompanyScope.All(), PermissionCatalog.PayrollPayslipsView);
        await AddUserAsync(app, "outra", CompanyScope.Specific([CompanyId.From(elsewhere).Value]).Value,
            PermissionCatalog.PayrollRunsView);

        var denied = app.NewBrowser();
        await denied.LoginAsync("semFolha");
        var outsider = app.NewBrowser();
        await outsider.LoginAsync("outra");
        var hidden = await outsider.GetAsync($"{Runs}/{run}/comparison");

        Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync($"{Runs}/{run}/comparison")).StatusCode);
        Assert.Equal((HttpStatusCode.NotFound, "payroll.run.not_found"),
            (hidden.StatusCode, Text(await Browser.JsonAsync(hidden), "code")));
    }

    [Fact]
    public async Task CopiaOsLancamentosDoMesAnteriorComPreviaTrilhaESemSobrescrever()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        var ana = await HireAsync(browser, company, "Ana", "12345678909", "2025-03-10");
        var bia = await HireAsync(browser, company, "Bia", "52998224725", "2025-03-10");
        var december = await OpenAsync(browser, company, "12/2025");
        var january = await OpenAsync(browser, company, "01/2026");
        var entry = new { description = "Hora extra", type = "earning", amount = 100m, inss = true, irrf = true, fgts = true };
        await MoveAsync(browser, december, ana, dependents: 1, entries: entry);
        await MoveAsync(browser, december, bia, entries: entry);
        await MoveAsync(browser, january, bia);
        await AddUserAsync(app, "soLeitura", CompanyScope.All(), PermissionCatalog.PayrollRunsView);
        var reader = app.NewBrowser();
        await reader.LoginAsync("soLeitura");
        var path = $"{Runs}/{january}/previous-entries";

        var preview = await Browser.JsonAsync(await reader.GetAsync(path));
        var items = preview.GetProperty("items").EnumerateArray().ToList();
        var chosen = new
        {
            items = items.Select(item => new { employmentId = Id(item), sourceVersion = Text(item, "sourceVersion") })
        };
        var denied = await reader.PostAsync(path, chosen);
        var result = await Browser.JsonAsync(await browser.PostAsync(path, chosen));
        var again = await Browser.JsonAsync(await browser.PostAsync(path, chosen));

        Assert.Equal("12/2025", Text(preview, "previousCompetence"));
        Assert.Equal([null, "has_movement"], items.Select(item => Text(item, "skip")));
        Assert.Equal("Hora extra", Text(items[0].GetProperty("entries")[0], "description"));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(ana, Assert.Single(result.GetProperty("copied").EnumerateArray()).GetGuid());
        Assert.Equal("has_movement", Text(Assert.Single(result.GetProperty("skipped").EnumerateArray()), "reason"));
        Assert.Empty(again.GetProperty("copied").EnumerateArray());
        var line = (await Browser.JsonAsync(await browser.GetAsync($"{Runs}/{january}")))
            .GetProperty("items")[0].GetProperty("movement");
        Assert.Equal((1, 1), (line.GetProperty("dependents").GetInt32(), line.GetProperty("entries").GetArrayLength()));
        Assert.NotNull(Text(line, "version"));
        // A trilha registra a cópia como qualquer outra gravação.
        await using var connection = new NpgsqlConnection(app.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM payroll.movement_changes c JOIN payroll.runs r ON r.id = c.run_id "
            + $"WHERE c.employment_id = '{ana}' AND r.competence = '2026-01-01' AND c.before_dependents IS NULL",
            connection);
        Assert.Equal(1L, await command.ExecuteScalarAsync());
    }

    [Fact]
    public async Task ComparacaoECopiaUsamOsMesmosVinculosDaFolhaComDesligadoEReadmitido()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        var ana = await HireAsync(browser, company, "Ana", "12345678909", "2025-03-10");
        var bia = await HireAsync(browser, company, "Bia", "52998224725", "2025-03-10");
        var caio = await HireAsync(browser, company, "Caio", "11144477735", "2025-03-10");
        var november = await OpenAsync(browser, company, "11/2025");
        var december = await OpenAsync(browser, company, "12/2025");
        var january = await OpenAsync(browser, company, "01/2026");
        var entry = new { description = "Hora extra", type = "earning", amount = 100m, inss = true, irrf = true, fgts = true };
        // Caio saiu em novembro, mas já tinha movimento em dezembro e em janeiro: fica registrado nas folhas.
        await MoveAsync(browser, november, caio, entries: entry);
        await MoveAsync(browser, december, caio, entries: entry);
        await MoveAsync(browser, january, caio);
        await TerminateAsync(browser, caio, "2025-11-30");
        // Bia saiu em janeiro (o mês da saída já não entra na folha) e tem um vínculo novo, com o mesmo CPF.
        await MoveAsync(browser, december, bia, entries: entry);
        await TerminateAsync(browser, bia, "2026-01-01");
        var back = await HireAsync(browser, company, "Bia", "52998224725", "2026-01-01");
        await CalculateAsync(browser, december);
        await CalculateAsync(browser, january);

        var items = (await GetAsync(browser, january)).GetProperty("items").EnumerateArray().ToList();

        // Caio não estava em nenhuma das duas; o vínculo antigo de Bia saiu e o novo entrou, uma vez cada.
        Assert.Equal([ana, bia, back], items.Select(Id).OrderBy(id => id == ana ? 0 : id == bia ? 1 : 2));
        var old = items.Single(item => Id(item) == bia);
        Assert.Equal(("left", "terminated"), (Text(old, "membership"), Text(old.GetProperty("current"), "state")));
        Assert.Equal("entered", Text(items.Single(item => Id(item) == back), "membership"));
        Assert.Equal("stayed", Text(items.Single(item => Id(item) == ana), "membership"));

        // Caio some da comparação, mas segue nas folhas: a tela precisa dizer.
        Assert.Equal(1, (await GetAsync(browser, january)).GetProperty("leftOut").GetInt32());

        // Não se copia para quem saiu antes da competência, mesmo que ainda conste na folha.
        var path = $"{Runs}/{january}/previous-entries";
        var preview = await Browser.JsonAsync(await browser.GetAsync(path));
        Assert.Empty(preview.GetProperty("items").EnumerateArray());
        var forced = await browser.PostAsync(path, new { items = new[] { new { employmentId = bia, sourceVersion = "1" } } });
        Assert.Equal((HttpStatusCode.NotFound, "payroll.employment_not_in_run"),
            (forced.StatusCode, Text(await Browser.JsonAsync(forced), "code")));
    }

    [Fact]
    public async Task APrimeiraCompetenciaPossivelNaoTemMesAnteriorENaoDaErroInterno()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        var run = await OpenAsync(browser, company, "01/0001");

        foreach (var path in new[] { "comparison", "previous-entries" })
        {
            var response = await browser.GetAsync($"{Runs}/{run}/{path}");
            Assert.Equal((HttpStatusCode.BadRequest, "payroll.run.no_previous_competence"),
                (response.StatusCode, Text(await Browser.JsonAsync(response), "code")));
        }
    }

    private static async Task TerminateAsync(Browser browser, Guid employee, string date)
    {
        var list = await Browser.JsonAsync(await browser.GetAsync("/employees?pageSize=100"));
        var version = Text(list.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == employee), "version");
        (await browser.PutAsync($"/employees/{employee}/termination", new { terminationDate = date, reason = "Fim", version }))
            .EnsureSuccessStatusCode();
    }

    private static Guid Id(JsonElement item) => item.GetProperty("employment").GetProperty("id").GetGuid();

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();

    private static async Task<JsonElement> GetAsync(Browser browser, Guid run) =>
        await Browser.JsonAsync(await browser.GetAsync($"{Runs}/{run}/comparison"));

    private static async Task CalculateAsync(Browser browser, Guid run) =>
        (await browser.PostAsync($"{Runs}/{run}/calculate", new { idempotencyKey = Guid.NewGuid().ToString() }))
        .EnsureSuccessStatusCode();

    private static async Task MoveAsync(
        Browser browser, Guid run, Guid employee, int dependents = 0, bool offPayroll = false,
        params object[] entries)
    {
        var sheet = await Browser.JsonAsync(await browser.GetAsync($"{Runs}/{run}"));
        var version = sheet.GetProperty("items").EnumerateArray().Single(item => Id(item) == employee)
            .GetProperty("movement").GetProperty("version").GetString();
        (await browser.PutAsync($"{Runs}/{run}/movements/{employee}", new
        {
            version,
            dependents,
            offPayroll,
            offPayrollReason = offPayroll ? "Desligada" : null,
            entries
        })).EnsureSuccessStatusCode();
    }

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
            baseSalary = 6000m,
            jobTitle = "Analista"
        }))).GetProperty("id").GetGuid();

    private static async Task<Guid> OpenAsync(Browser browser, Guid company, string competence) =>
        (await Browser.JsonAsync(await browser.PostAsync(
            Runs, new { companyId = company, competence, paymentMonth = "01/2026" }))).GetProperty("id").GetGuid();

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
