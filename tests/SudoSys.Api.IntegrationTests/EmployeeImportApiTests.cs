using System.Net;
using System.Text;
using System.Text.Json;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

// CPFs e nomes fictícios.
[Collection(PostgreSqlGroup.Name)]
public sealed class EmployeeImportApiTests(PostgreSql database)
{
    private const string Header = "nome;cpf;admissao;salario;cargo\n";

    private const string Counts = """
        SELECT concat_ws('|', (SELECT count(*) FROM registry.people), (SELECT count(*) FROM registry.employments),
            (SELECT count(*) FROM registry.salary_records), (SELECT count(*) FROM registry.record_changes))
        """;

    [Fact]
    public async Task PreviaNaoGravaEConfirmacaoGravaTudoComATrilhaDoCadastro()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "Empresa Um", "11222333000181");
        var path = $"/companies/{company}/employee-imports";
        var file = Header + "Ana Fictícia;123.456.789-09;05/03/2026;2.345,67;Auxiliar\n"
            + "Bruno Fictício;1234567890;01/04/2026;3000;Analista\n";
        var before = await TextAsync(app, Counts);

        var preview = await Browser.JsonAsync(await browser.PostCsvAsync($"{path}/preview", file));

        Assert.Equal((2, 0, 0), Totals(preview));
        Assert.Equal(before, await TextAsync(app, Counts));

        var done = await Browser.JsonAsync(await browser.PostCsvAsync(path, file));

        Assert.Equal((2, 0, 2), Totals(done));
        var employees = await Browser.JsonAsync(await browser.GetAsync($"/employees?companyId={company}"));
        var bruno = employees.GetProperty("items")[1];
        Assert.Equal(("01234567890", "2026-04-01", 3000m), (
            bruno.GetProperty("cpf").GetString(), bruno.GetProperty("admissionDate").GetString(),
            bruno.GetProperty("baseSalary").GetDecimal()));
        var history = await Browser.JsonAsync(
            await browser.GetAsync($"/employees/{bruno.GetProperty("id").GetGuid()}/history"));
        Assert.Equal(4, history.GetProperty("total").GetInt32());

        // O mesmo arquivo de novo: já estão na empresa e nada é gravado.
        var after = await TextAsync(app, Counts);
        var again = await Browser.JsonAsync(await browser.PostCsvAsync(path, file));
        Assert.Equal((2, 2, 0), Totals(again));
        Assert.Equal(["2:cpf:employee_import.already_employed", "3:cpf:employee_import.already_employed"], Errors(again));
        Assert.Equal(after, await TextAsync(app, Counts));
    }

    [Fact]
    public async Task UmaLinhaComErroImpedeAImportacaoInteira()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, _) = await TerminationTests.HireAsync(browser, "2026-03-16");
        var company = await CompanyAsync(browser, "Empresa Dois", "11222333000181");
        var path = $"/companies/{company}/employee-imports";
        var file = Header
            + "Ana Fictícia;01234567890;05/03/2026;1000;Auxiliar\n"
            + "Outro Nome;12345678909;05/03/2026;1000;Auxiliar\n"
            + "Carla;11111111111;05/03/2026;1000;Auxiliar\n"
            + "Ana Fictícia;012.345.678-90;05/03/2026;1000;Auxiliar\n"
            + ";98765432100;05/03/2026;1000;Auxiliar\n"
            + "Davi;52998224725;05/03/2026;0;Auxiliar\n"
            + "Eva;39053344705;31/02/2026;1000;Auxiliar\n";
        var before = await TextAsync(app, Counts);

        var result = await Browser.JsonAsync(await browser.PostCsvAsync(path, file));

        Assert.Equal((7, 6, 0), Totals(result));
        Assert.Equal(
            [
                "3:nome:person.name_mismatch", "4:cpf:cpf.invalid", "5:cpf:employee_import.duplicate_cpf",
                "6:nome:person.name.invalid", "7:salario:employment.base_salary.invalid",
                "8:admissao:employee_import.date_invalid"
            ],
            Errors(result));
        Assert.Equal(before, await TextAsync(app, Counts));
    }

    [Fact]
    public async Task ReaproveitaAPessoaDeOutraEmpresaComOMesmoNome()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        await TerminationTests.HireAsync(browser, "2026-03-16");
        var company = await CompanyAsync(browser, "Empresa Dois", "11222333000181");

        var done = await Browser.JsonAsync(await browser.PostCsvAsync(
            $"/companies/{company}/employee-imports", Header + "pessoa de teste;12345678909;05/03/2026;1000;Auxiliar\n"));

        Assert.Equal((1, 0, 1), Totals(done));
        Assert.Equal("1", await TextAsync(app, "SELECT count(*)::text FROM registry.people"));
    }

    [Fact]
    public async Task ExigePermissaoDeCriarERespeitaOAlcance()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var mine = await CompanyAsync(master, "Empresa Um", "11222333000181");
        var (other, _) = await TerminationTests.HireAsync(master, "2026-03-16");
        var scope = CompanyScope.Specific([CompanyId.From(mine).Value]).Value;
        await SalaryHistoryApiTests.AddUserAsync(
            app, "digitador", scope, PermissionCatalog.RegistryEmployeesCreate, PermissionCatalog.RegistryEmployeesView);
        await SalaryHistoryApiTests.AddUserAsync(app, "leitor", scope, PermissionCatalog.RegistryEmployeesView);
        var clerk = app.NewBrowser();
        await clerk.LoginAsync("digitador");
        var reader = app.NewBrowser();
        await reader.LoginAsync("leitor");
        var file = Header + "Outro Nome;12345678909;05/03/2026;1000;Auxiliar\n";

        var forbidden = await reader.PostCsvAsync($"/companies/{mine}/employee-imports/preview", file);
        var outside = await clerk.PostCsvAsync($"/companies/{other}/employee-imports/preview", file);
        var hidden = await Browser.JsonAsync(await clerk.PostCsvAsync($"/companies/{mine}/employee-imports", file));
        var anonymous = await app.NewBrowser().PostCsvAsync($"/companies/{mine}/employee-imports", file);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, outside.StatusCode);
        // A pessoa está fora do alcance: recusa sem dizer o motivo, como no cadastro manual.
        Assert.Equal(["2:-:registry.refused"], Errors(hidden));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task RecusaArquivoInvalidoEEntregaOModelo()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "Empresa Um", "11222333000181");

        var invalid = await browser.PostCsvAsync($"/companies/{company}/employee-imports", "qualquer;coisa\n1;2\n");
        var large = await browser.PostCsvAsync(
            $"/companies/{company}/employee-imports/preview", Header + new string('x', 300_000));
        var template = await app.NewBrowser().GetAsync("/employees/import-template");

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("employee_import.header_invalid",
            (await Browser.JsonAsync(invalid)).GetProperty("code").GetString());
        Assert.Equal("employee_import.file_too_large",
            (await Browser.JsonAsync(large)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, template.StatusCode);
        Assert.Equal("text/csv", template.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", template.Content.Headers.ContentDisposition?.DispositionType);
        Assert.EndsWith(Header.TrimEnd(), (await template.Content.ReadAsStringAsync()).TrimEnd());
    }

    private static async Task<Guid> CompanyAsync(Browser browser, string name, string cnpj) =>
        (await Browser.JsonAsync(await browser.PostAsync("/companies", new { legalName = name, cnpj })))
        .GetProperty("id").GetGuid();

    private static (int Total, int Invalid, int Imported) Totals(JsonElement result) => (
        result.GetProperty("rows").GetArrayLength(), result.GetProperty("invalid").GetInt32(),
        result.GetProperty("imported").GetInt32());

    private static string[] Errors(JsonElement result) =>
    [
        .. result.GetProperty("rows").EnumerateArray().SelectMany(row => row.GetProperty("errors").EnumerateArray()
            .Select(error => $"{row.GetProperty("line").GetInt32()}:{error.GetProperty("column").GetString() ?? "-"}:"
                + error.GetProperty("code").GetString()))
    ];

    private static async Task<string> TextAsync(ApiApp app, string sql)
    {
        await using var connection = new Npgsql.NpgsqlConnection(app.ConnectionString);
        await connection.OpenAsync();
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        return (string)(await command.ExecuteScalarAsync())!;
    }
}
