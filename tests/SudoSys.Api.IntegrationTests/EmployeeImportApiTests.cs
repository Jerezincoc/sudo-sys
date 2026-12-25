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
    public async Task AdmissaoDoESocialPassaPelaMesmaPreviaEGravacao()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "Empresa Um", "11222333000181");
        var path = $"/companies/{company}/employee-imports";
        var file = EsocialAdmissionTests.Admission(1);

        var preview = await Browser.JsonAsync(await browser.PostCsvAsync($"{path}/preview", file));
        Assert.Equal((1, 0, 0), Totals(preview));

        var done = await Browser.JsonAsync(await browser.PostCsvAsync(path, file));
        Assert.Equal((1, 0, 1), Totals(done));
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

    [Fact]
    public async Task ImportacoesSimultaneasNaoDuplicamOVinculo()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        await TerminationTests.HireAsync(browser, "2026-03-16");
        var company = await CompanyAsync(browser, "Empresa Dois", "11222333000181");
        var path = $"/companies/{company}/employee-imports";

        // Segura a empresa por fora até as duas estarem paradas no banco: a sobreposição é certa.
        await using var holder = new Npgsql.NpgsqlConnection(app.ConnectionString);
        await holder.OpenAsync();
        await using var transaction = await holder.BeginTransactionAsync();
        await using (var hold = new Npgsql.NpgsqlCommand(
            $"SELECT 1 FROM registry.companies WHERE id = '{company}' FOR UPDATE", holder, transaction))
        {
            await hold.ExecuteScalarAsync();
        }

        var imports = new List<string> { "05/03/2026", "06/03/2026" }.Select(date => browser.PostCsvAsync(
            path, Header + $"Pessoa de Teste;12345678909;{date};1000;Auxiliar\n")).ToList();
        for (var attempt = 0; await TextAsync(app, """
            SELECT count(*)::text FROM pg_stat_activity
            WHERE datname = current_database() AND wait_event_type = 'Lock'
            """) != "2"; attempt++)
        {
            Assert.True(attempt < 200, "As importações não chegaram ao banco.");
            await Task.Delay(50);
        }

        await transaction.RollbackAsync();
        var results = await Task.WhenAll(imports.Select(async import => await Browser.JsonAsync(await import)));

        Assert.Equal([0, 1], results.Select(result => result.GetProperty("imported").GetInt32()).Order());
        Assert.Equal("1", await TextAsync(
            app, $"SELECT count(*)::text FROM registry.employments WHERE company_id = '{company}'"));
    }

    [Fact]
    public async Task ImpasseNoBancoViraConflitoENaoErroInterno()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "Empresa Um", "11222333000181");
        await TextAsync(app, """
            CREATE FUNCTION registry.deadlock() RETURNS trigger LANGUAGE plpgsql AS
                $$ BEGIN RAISE EXCEPTION USING ERRCODE = '40P01'; END $$;
            CREATE TRIGGER deadlock BEFORE INSERT ON registry.people
                FOR EACH ROW EXECUTE FUNCTION registry.deadlock();
            SELECT 'ok';
            """);

        var imported = await browser.PostCsvAsync(
            $"/companies/{company}/employee-imports", Header + "Ana;12345678909;05/03/2026;1000;Auxiliar\n");
        var manual = await browser.PostAsync("/employees", new
        {
            companyId = company, name = "Ana", cpf = "12345678909", admissionDate = "2026-03-05",
            baseSalary = 1000m, jobTitle = "Auxiliar"
        });

        Assert.Equal(HttpStatusCode.Conflict, imported.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, manual.StatusCode);
    }

    [Theory]
    [InlineData(300_000, false)]
    [InlineData(2_000_000, false)]
    [InlineData(2_000_000, true)]
    public async Task ArquivoGrandeDemaisERecusadoNoServidorReal(int size, bool chunked)
    {
        await using var app = await ApiApp.StartAsync(database, (ApiApp.RealServer, "1"));
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "Empresa Um", "11222333000181");
        var content = new StringContent(Header + new string('x', size), Encoding.UTF8, "text/csv");
        if (chunked)
        {
            content.Headers.ContentLength = null;
        }

        var response = await browser.PostContentAsync(
            $"/companies/{company}/employee-imports/preview", content, chunked);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("employee_import.file_too_large",
            (await Browser.JsonAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task RegistraCadaConferenciaSemDadosPessoaisELimitaARepeticao()
    {
        await using var app = await ApiApp.StartAsync(database, ("SudoSys:RateLimit:ImportPerMinute", "2"));
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "Empresa Um", "11222333000181");
        var path = $"/companies/{company}/employee-imports/preview";
        var file = Header + "Ana Fictícia;12345678909;05/03/2026;1000;Auxiliar\n";

        var first = await browser.PostCsvAsync(path, file);
        var second = await browser.PostCsvAsync(path, file);
        var third = await browser.PostCsvAsync(path, file);

        Assert.Equal(
            (HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests),
            (first.StatusCode, second.StatusCode, third.StatusCode));
        var entries = app.Logs.Where(line => line.Contains("Employee import", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, entry =>
        {
            Assert.Contains(company.ToString(), entry, StringComparison.Ordinal);
            Assert.DoesNotContain("12345678909", entry, StringComparison.Ordinal);
            Assert.DoesNotContain("Ana Fict", entry, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ReconheceONomeDecompostoEMostraOCpfCompletado()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var first = await CompanyAsync(browser, "Empresa Um", "11222333000181");
        var second = await CompanyAsync(browser, "Empresa Dois", "12ABC34501DE35");
        var composed = "Jo\u00e3o Fict\u00edcio";
        var line = ";1234567890;05/03/2026;1000;Auxiliar\n";
        await browser.PostCsvAsync($"/companies/{first}/employee-imports", Header + composed + line);

        var done = await Browser.JsonAsync(await browser.PostCsvAsync(
            $"/companies/{second}/employee-imports",
            Header + composed.Normalize(NormalizationForm.FormD) + line));

        Assert.Equal((1, 0, 1), Totals(done));
        Assert.Equal("01234567890", done.GetProperty("rows")[0].GetProperty("completedCpf").GetString());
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
