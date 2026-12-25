using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.Payroll.Application;
using SudoSys.Payroll.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class PayrollCalculationApiTests(PostgreSql database)
{
    private const string Runs = "/payroll/runs";

    [Fact]
    public async Task CalculaAFolhaEGuardaResultadoLinhasEMemoria()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"), ("Bia", "52998224725", "2026-01-12"));

        var response = await CalculateAsync(sheet);
        var summary = await Browser.JsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("calculated", false), (Text(summary, "state"), summary.GetProperty("replayed").GetBoolean()));
        Assert.Equal((1, 0, 1, 0), Counts(summary));
        Assert.Equal("calculated", await StateAsync(app));
        Assert.Equal(1L, await ScalarAsync(app,
            "SELECT count(*) FROM payroll.calculations WHERE replaced_at_utc IS NULL AND salary = 6000 "
            + "AND inss = 641.51 AND irrf = 385.10 AND net = 4973.39 AND fgts = 480 AND dependents = 0 "
            + "AND payment_month = '2026-01-01' AND engine_version <> '' AND rounding_decimals = 2 "
            + "AND inss_table_from = '2026-01-01' AND length(fingerprint) = 64"));
        Assert.Equal(3L, await ScalarAsync(app, "SELECT count(*) FROM payroll.calculation_lines"));
        Assert.Equal(1L, await ScalarAsync(app,
            "SELECT count(*) FROM payroll.calculation_steps WHERE value = 121.575"));
        Assert.Equal("Succeeded", await TextAsync(app, "SELECT status FROM payroll.jobs"));
    }

    [Fact]
    public async Task RecalculoIgualNaoCriaResultadoEMudancaPreservaOHistorico()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"), ("Bia", "52998224725", "2025-03-10"));
        await CalculateAsync(sheet);

        var same = await Browser.JsonAsync(await CalculateAsync(sheet));
        await SaveMovementAsync(sheet, sheet.Employees[0], dependents: 1);
        var changed = await Browser.JsonAsync(await CalculateAsync(sheet));

        Assert.Equal((0, 2, 0, 0), Counts(same));
        Assert.Equal((1, 1, 0, 0), Counts(changed));
        Assert.Equal(3L, await ScalarAsync(app, "SELECT count(*) FROM payroll.calculations"));
        Assert.Equal(1L, await ScalarAsync(app,
            "SELECT count(*) FROM payroll.calculations WHERE replaced_at_utc IS NOT NULL AND dependents = 0"));

        // O histórico não se reescreve nem direto no banco.
        foreach (var sql in new[]
        {
            "UPDATE payroll.calculations SET net = 1", "DELETE FROM payroll.calculations",
            "UPDATE payroll.calculations SET replaced_at_utc = now() WHERE replaced_at_utc IS NOT NULL",
            "UPDATE payroll.calculation_lines SET amount = 1", "DELETE FROM payroll.calculation_steps"
        })
        {
            await Assert.ThrowsAsync<PostgresException>(() => PostgreSql.ExecuteAsync(app.ConnectionString, sql));
        }
    }

    [Fact]
    public async Task CalculaSoOsEscolhidosEIgnoraQuemEstaForaDaFolha()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"), ("Bia", "52998224725", "2025-03-10"));
        var (ana, bia) = (sheet.Employees[0], sheet.Employees[1]);
        await sheet.Browser.PutAsync($"{Runs}/{sheet.Run}/movements/{bia}",
            new { dependents = 0, offPayroll = true, offPayrollReason = "Desligada", entries = Array.Empty<object>() });

        var one = await Browser.JsonAsync(await CalculateAsync(sheet, employmentIds: [ana]));
        var off = await Browser.JsonAsync(await CalculateAsync(sheet, employmentIds: [bia]));
        var unknown = await CalculateAsync(sheet, employmentIds: [Guid.NewGuid()]);
        var empty = await CalculateAsync(sheet, employmentIds: []);
        var noKey = await sheet.Browser.PostAsync($"{Runs}/{sheet.Run}/calculate", new { });

        Assert.Equal((1, 0, 0, 0), Counts(one));
        Assert.Equal((0, 0, 0, 1), Counts(off));
        Assert.Equal(1L, await ScalarAsync(app, "SELECT count(*) FROM payroll.calculations"));
        await Refused(unknown, HttpStatusCode.NotFound, "payroll.employment_not_in_run");
        await Refused(empty, HttpStatusCode.BadRequest, "payroll.calculation.selection_empty");
        await Refused(noKey, HttpStatusCode.BadRequest, "payroll.calculation.idempotency_key_invalid");
    }

    [Fact]
    public async Task ChaveRepetidaNaoCalculaDeNovoENaoServeParaOutroPedido()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        var first = await Browser.JsonAsync(await CalculateAsync(sheet, "chave-1"));
        await SaveMovementAsync(sheet, sheet.Employees[0], dependents: 1);

        var again = await Browser.JsonAsync(await CalculateAsync(sheet, "chave-1"));
        var other = await CalculateAsync(sheet, "chave-1", [sheet.Employees[0]]);

        Assert.True(again.GetProperty("replayed").GetBoolean());
        Assert.Equal(first.GetProperty("jobId").GetGuid(), again.GetProperty("jobId").GetGuid());
        Assert.Equal((1, 0, 0, 0), Counts(again));
        Assert.Equal(1L, await ScalarAsync(app, "SELECT count(*) FROM payroll.calculations"));
        await Refused(other, HttpStatusCode.Conflict, "payroll.calculation.idempotency_key_reused");
    }

    [Fact]
    public async Task GetDaFolhaLeOsVinculosNumaConsultaERecortaAPaginaDela()
    {
        await using var app = await ApiApp.StartAsync(database, (ApiApp.LogSql, "true"));
        var sheet = await SheetAsync(
            app, ("Caio", "11144477735", "2025-03-10"), ("Ana", "12345678909", "2025-03-10"),
            ("Bia", "52998224725", "2025-03-10"));
        app.Logs.Clear();

        var page = await Browser.JsonAsync(
            await sheet.Browser.GetAsync($"{Runs}/{sheet.Run}?page=2&pageSize=2"));
        var queries = app.Logs.Count(line =>
            line.Contains("Executed DbCommand", StringComparison.Ordinal)
            && line.Contains("registry.people", StringComparison.Ordinal));
        var invalid = await sheet.Browser.GetAsync($"{Runs}/{sheet.Run}?page=1&pageSize=201");

        // Duas leituras paginadas à parte podem repetir ou perder um vínculo admitido entre elas.
        Assert.Equal(1, queries);
        Assert.Equal((3, 2, 2), (
            page.GetProperty("total").GetInt32(), page.GetProperty("page").GetInt32(),
            page.GetProperty("pageSize").GetInt32()));
        Assert.Equal("Caio", Text(Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("employment"), "name"));
        Assert.Equal(3, page.GetProperty("counts").GetProperty("lines").GetInt32());
        await Refused(invalid, HttpStatusCode.BadRequest, "registry.page.invalid");
    }

    [Fact]
    public async Task DoisCalculosSimultaneosUmERecusado()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        await SlowInsertsAsync(app, seconds: 2);

        var first = CalculateAsync(sheet);
        // O job em execução é visível de fora antes de o cálculo terminar.
        await WaitAsync(app, "SELECT count(*) FROM payroll.jobs WHERE status = 'Running'", 1);
        var during = await StateAsync(app);
        var second = await CalculateAsync(sheet);
        var finished = await first;

        Assert.Equal("calculating", during);
        await Refused(second, HttpStatusCode.Conflict, "payroll.calculation.in_progress");
        Assert.Equal(HttpStatusCode.OK, finished.StatusCode);
        Assert.Equal(1L, await ScalarAsync(app, "SELECT count(*) FROM payroll.jobs"));
        Assert.Equal(1L, await ScalarAsync(app, "SELECT count(*) FROM payroll.calculations"));
    }

    [Fact]
    public async Task JobOrfaoViraInterrompidoPorQuemObtiverOLock()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        // Como fica quando o processo morre no meio do cálculo.
        await PostgreSql.ExecuteAsync(app.ConnectionString, """
            INSERT INTO payroll.jobs (id, office_id, run_id, idempotency_key, selection_hash, status,
                previous_state, requested_by, started_at_utc, calculated, unchanged, blocked, off_payroll)
            SELECT gen_random_uuid(), office_id, id, 'perdida', '', 'Running', 'Open', gen_random_uuid(), now(),
                0, 0, 0, 0 FROM payroll.runs;
            UPDATE payroll.runs SET state = 'Calculating';
            """);

        var response = await CalculateAsync(sheet);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Interrupted", await TextAsync(app,
            "SELECT status FROM payroll.jobs WHERE idempotency_key = 'perdida' AND finished_at_utc IS NOT NULL"));
        Assert.Equal("calculated", await StateAsync(app));
    }

    [Fact]
    public async Task FalhaNaoDeixaResultadoParcialEAMesmaChaveTentaDeNovo()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"), ("Bia", "52998224725", "2025-03-10"));
        await PostgreSql.ExecuteAsync(app.ConnectionString, $$"""
            CREATE FUNCTION fail_one() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.employment_id = '{{sheet.Employees[1]}}' THEN RAISE EXCEPTION 'falha induzida'; END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER fail_one BEFORE INSERT ON payroll.calculations FOR EACH ROW EXECUTE FUNCTION fail_one();
            """);

        var failed = await CalculateAsync(sheet, "chave-1");

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.Equal(0L, await ScalarAsync(app,
            "SELECT (SELECT count(*) FROM payroll.calculations) + (SELECT count(*) FROM payroll.calculation_lines)"));
        Assert.Equal("Failed", await TextAsync(app, "SELECT status FROM payroll.jobs"));
        Assert.Equal("open", await StateAsync(app));

        await PostgreSql.ExecuteAsync(app.ConnectionString, "DROP TRIGGER fail_one ON payroll.calculations");
        var retried = await Browser.JsonAsync(await CalculateAsync(sheet, "chave-1"));

        Assert.Equal((2, 0, 0, 0), Counts(retried));
        Assert.Equal(1L, await ScalarAsync(app, "SELECT count(*) FROM payroll.jobs WHERE status = 'Succeeded'"));
    }

    [Fact]
    public async Task DesconexaoDoClienteNaoCancelaOCalculo()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        await SlowInsertsAsync(app, seconds: 2);
        using var client = app.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Runs}/{sheet.Run}/calculate")
        {
            Content = JsonContent.Create(new { idempotencyKey = "abandonada" })
        };
        request.Headers.Add("X-SudoSys-Csrf", "1");
        request.Headers.Authorization = new("Bearer", sheet.Browser.AccessToken);
        using var leaving = new CancellationTokenSource();

        var pending = client.SendAsync(request, leaving.Token);
        await WaitAsync(app, "SELECT count(*) FROM payroll.jobs WHERE status = 'Running'", 1);
        await leaving.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        await WaitAsync(app, "SELECT count(*) FROM payroll.jobs WHERE status = 'Succeeded'", 1);
        Assert.Equal(1L, await ScalarAsync(app, "SELECT count(*) FROM payroll.calculations"));
    }

    [Fact]
    public async Task ExigePermissaoDeCalcularEOAlcancePorEmpresa()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        var elsewhere = await CompanyAsync(sheet.Browser, "11222333000181");
        await AddUserAsync(app, "editor", CompanyScope.All(),
            PermissionCatalog.PayrollRunsView, PermissionCatalog.PayrollRunsEdit, PermissionCatalog.PayrollRunsCheck);
        await AddUserAsync(app, "outra", CompanyScope.Specific([CompanyId.From(elsewhere).Value]).Value,
            PermissionCatalog.PayrollRunsCalculate);
        var editor = app.NewBrowser();
        await editor.LoginAsync("editor");
        var outsider = app.NewBrowser();
        await outsider.LoginAsync("outra");

        Assert.Equal(
            HttpStatusCode.Forbidden, (await CalculateAsync(sheet with { Browser = editor })).StatusCode);
        await Refused(
            await CalculateAsync(sheet with { Browser = outsider }),
            HttpStatusCode.NotFound, "payroll.run.not_found");
        Assert.Equal(0L, await ScalarAsync(app, "SELECT count(*) FROM payroll.jobs"));
    }

    [Fact]
    public async Task MostraAMemoriaDoCalculoComEntradasTabelasEPassos()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        await CalculateAsync(sheet);

        var memory = await MemoryAsync(sheet, await CalculationIdAsync(app));

        Assert.Equal(("current", false), (Text(memory, "status"), memory.GetProperty("checked").GetBoolean()));
        Assert.Equal("Ana", Text(memory.GetProperty("employment"), "name"));
        Assert.Equal(6000m, memory.GetProperty("inputs").GetProperty("salary").GetDecimal());
        Assert.Equal(4973.39m, memory.GetProperty("totals").GetProperty("net").GetDecimal());
        Assert.Equal(6000m, memory.GetProperty("bases").GetProperty("inss").GetDecimal());
        Assert.Equal("AwayFromZero", Text(memory.GetProperty("rounding"), "mode"));
        Assert.Equal(
            ["salary", "inss", "irrf"],
            memory.GetProperty("lines").EnumerateArray().Select(line => Text(line, "kind")));
        var inss = memory.GetProperty("memory")[0];
        Assert.Equal("inss", Text(inss, "tax"));
        Assert.Equal(121.575m, inss.GetProperty("steps")[0].GetProperty("value").GetDecimal());
        Assert.Equal("01/2026", Text(memory.GetProperty("tables")[0], "effectiveFrom"));
    }

    [Fact]
    public async Task ConferenciaValeNoResultadoAtualECaiQuandoUmaEntradaMuda()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        var employee = sheet.Employees[0];
        await CalculateAsync(sheet);
        var first = await CalculationIdAsync(app);
        var check = $"/payroll/calculations/{first}/check";

        Assert.Equal(HttpStatusCode.OK, (await sheet.Browser.PutAsync(check, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await sheet.Browser.PutAsync(check, new { })).StatusCode);
        await CalculateAsync(sheet);
        var kept = await MemoryAsync(sheet, first);

        Assert.True(kept.GetProperty("checked").GetBoolean());
        Assert.Equal(1L, await ScalarAsync(app, "SELECT count(*) FROM payroll.checks"));

        // Conferir não bloqueia a edição; a mudança derruba a conferência na leitura.
        await SaveMovementAsync(sheet, employee, dependents: 1);
        var stale = await MemoryAsync(sheet, first);
        Assert.Equal(("outdated", false), (Text(stale, "status"), stale.GetProperty("checked").GetBoolean()));
        await Refused(
            await sheet.Browser.PutAsync(check, new { }), HttpStatusCode.Conflict, "payroll.calculation.outdated");

        await CalculateAsync(sheet);
        await Refused(
            await sheet.Browser.PutAsync(check, new { }), HttpStatusCode.Conflict, "payroll.calculation.superseded");
        Assert.Equal("superseded", Text(await MemoryAsync(sheet, first), "status"));

        var second = await CalculationIdAsync(app);
        var recheck = $"/payroll/calculations/{second}/check";
        await sheet.Browser.PutAsync(recheck, new { });
        Assert.Equal(HttpStatusCode.OK, (await sheet.Browser.DeleteAsync(recheck)).StatusCode);
        Assert.False((await MemoryAsync(sheet, second)).GetProperty("checked").GetBoolean());
        Assert.Equal(3L, await ScalarAsync(app, "SELECT count(*) FROM payroll.checks"));
        await Assert.ThrowsAsync<PostgresException>(
            () => PostgreSql.ExecuteAsync(app.ConnectionString, "DELETE FROM payroll.checks"));
    }

    [Theory]
    [InlineData("salary")]
    [InlineData("admission")]
    [InlineData("table")]
    [InlineData("engine")]
    public async Task ConferenciaCaiComMudancaForaDoMovimento(string what)
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        await CalculateAsync(sheet);
        var id = await CalculationIdAsync(app);
        await sheet.Browser.PutAsync($"/payroll/calculations/{id}/check", new { });

        if (what is "salary" or "admission")
        {
            var history = await Browser.JsonAsync(
                await sheet.Browser.GetAsync($"/employees/{sheet.Employees[0]}/salary-history"));
            var changed = what == "salary"
                ? await sheet.Browser.PostAsync($"/employees/{sheet.Employees[0]}/salary-changes", new
                {
                    effectiveFrom = "01/2026",
                    baseSalary = 6500m,
                    jobTitle = "Analista",
                    version = Text(history, "version")
                })
                : await sheet.Browser.PutAsync($"/employees/{sheet.Employees[0]}", new
                {
                    name = "Ana",
                    cpf = "12345678909",
                    admissionDate = "2025-03-11",
                    baseSalary = 6000m,
                    jobTitle = "Analista",
                    version = Text(history, "version")
                });
            changed.EnsureSuccessStatusCode();
        }
        else if (what == "table")
        {
            await PostgreSql.ExecuteAsync(app.ConnectionString, "UPDATE payroll.fgts_tables SET rate = 0.09");
        }
        else
        {
            // Como um resultado gravado por uma versão anterior do cálculo: a impressão digital não bate.
            await PostgreSql.ExecuteAsync(app.ConnectionString, """
                ALTER TABLE payroll.calculations DISABLE TRIGGER calculations_only_replacement;
                UPDATE payroll.calculations SET engine_version = '0', fingerprint = repeat('0', 64);
                ALTER TABLE payroll.calculations ENABLE TRIGGER calculations_only_replacement;
                """);
        }

        var memory = await MemoryAsync(sheet, id);

        Assert.Equal(("outdated", false), (Text(memory, "status"), memory.GetProperty("checked").GetBoolean()));
    }

    [Fact]
    public async Task ConferenciaEMemoriaExigemPermissaoEAlcance()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        await CalculateAsync(sheet);
        var id = await CalculationIdAsync(app);
        var elsewhere = await CompanyAsync(sheet.Browser, "11222333000181");
        await AddUserAsync(app, "leitor", CompanyScope.All(),
            PermissionCatalog.PayrollRunsView, PermissionCatalog.PayrollRunsCalculate);
        await AddUserAsync(app, "outra", CompanyScope.Specific([CompanyId.From(elsewhere).Value]).Value,
            PermissionCatalog.PayrollRunsView, PermissionCatalog.PayrollRunsCheck);
        var reader = app.NewBrowser();
        await reader.LoginAsync("leitor");
        var outsider = app.NewBrowser();
        await outsider.LoginAsync("outra");
        var path = $"/payroll/calculations/{id}";

        Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PutAsync($"{path}/check", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.DeleteAsync($"{path}/check")).StatusCode);
        await Refused(await outsider.GetAsync(path), HttpStatusCode.NotFound, "payroll.calculation.not_found");
        await Refused(
            await outsider.PutAsync($"{path}/check", new { }),
            HttpStatusCode.NotFound, "payroll.calculation.not_found");
        Assert.Equal(0L, await ScalarAsync(app, "SELECT count(*) FROM payroll.checks"));
    }

    [Fact]
    public async Task OutroEscritorioNaoEnxergaOCalculo()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        await CalculateAsync(sheet);
        var id = await CalculationIdAsync(app);
        var services = new ServiceCollection();
        services.AddSingleton<ITenantContext>(new Tenant(OfficeId.New()));
        services.AddPayroll(app.ConnectionString);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<ICalculationStore>();

        Assert.Null(await store.FindAsync(id, default));
        Assert.Empty(await store.CurrentAsync(sheet.Run, sheet.Employees, default));
        await Assert.ThrowsAsync<PostgresException>(async () => await PostgreSql.ExecuteAsync(
            app.ConnectionString, $"""
            INSERT INTO payroll.checks (office_id, calculation_id, checked, author_id, at_utc)
            VALUES (gen_random_uuid(), '{id}', true, gen_random_uuid(), now())
            """));
    }

    [Fact]
    public async Task AFolhaTrazSituacaoTotaisConferenciaEAlertasPorLinha()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app,
            ("Ana", "12345678909", "2025-03-10"), ("Ana", "12345678909", "2025-06-01"),
            ("Bia", "52998224725", "2026-01-12"), ("Caio", "11144477735", "2025-03-10"));
        var (ana, outra, caio) = (sheet.Employees[0], sheet.Employees[1], sheet.Employees[3]);
        var before = await Browser.JsonAsync(await sheet.Browser.GetAsync($"{Runs}/{sheet.Run}"));

        await CalculateAsync(sheet);
        var checkedId = (Guid)(await ValueAsync(
            app, $"SELECT id FROM payroll.calculations WHERE employment_id = '{ana}'"))!;
        await sheet.Browser.PutAsync($"/payroll/calculations/{checkedId}/check", new { });
        await sheet.Browser.PutAsync($"{Runs}/{sheet.Run}/movements/{outra}", new
        {
            dependents = 0,
            offPayroll = false,
            entries = new[]
            {
                new { description = "Desconto", type = "deduction", amount = 6000m, inss = false, irrf = false, fgts = false }
            }
        });
        await CalculateAsync(sheet, employmentIds: [outra]);
        await sheet.Browser.PutAsync($"{Runs}/{sheet.Run}/movements/{caio}",
            new { dependents = 2, offPayroll = false, entries = Array.Empty<object>() });
        // Uma linha por página: os totais continuam sendo os da folha inteira.
        var paged = await Browser.JsonAsync(await sheet.Browser.GetAsync($"{Runs}/{sheet.Run}?page=1&pageSize=1"));
        var after = await Browser.JsonAsync(await sheet.Browser.GetAsync($"{Runs}/{sheet.Run}"));

        Assert.All(before.GetProperty("items").EnumerateArray(), row => Assert.Equal(
            JsonValueKind.Null, row.GetProperty("totals").ValueKind));
        Assert.Equal((4, 0, 0, 1, 3, 0, 0), Tally(before));
        var rows = after.GetProperty("items").EnumerateArray()
            .ToDictionary(row => row.GetProperty("employment").GetProperty("id").GetGuid());
        var first = rows[ana];
        Assert.Equal(("current", true), (Text(first, "situation"), first.GetProperty("checked").GetBoolean()));
        Assert.Equal(checkedId, first.GetProperty("calculationId").GetGuid());
        Assert.Equal(4973.39m, first.GetProperty("totals").GetProperty("net").GetDecimal());
        Assert.Contains("payroll.duplicate_cpf", Codes(first, "warnings"));
        Assert.Equal("current", Text(rows[outra], "situation"));
        Assert.Contains("payroll.net_negative", Codes(rows[outra], "warnings"));
        Assert.Equal("blocked", Text(rows[sheet.Employees[2]], "situation"));
        Assert.Equal(["payroll.movement.month_salary_required"], Codes(rows[sheet.Employees[2]], "impediments"));
        Assert.Equal("outdated", Text(rows[caio], "situation"));
        Assert.False(rows[caio].GetProperty("checked").GetBoolean());

        Assert.Equal((4, 2, 1, 1, 0, 0, 1), Tally(after));
        Assert.Equal(Tally(after), Tally(paged));
        Assert.Equal(1, paged.GetProperty("items").GetArrayLength());
        var totals = after.GetProperty("totals");
        Assert.Equal(18000m, totals.GetProperty("earnings").GetDecimal());
        Assert.Equal(1440m, totals.GetProperty("fgts").GetDecimal());
        Assert.Equal(
            totals.GetProperty("earnings").GetDecimal() - totals.GetProperty("deductions").GetDecimal(),
            totals.GetProperty("net").GetDecimal());
        Assert.Equal(totals.GetRawText(), paged.GetProperty("totals").GetRawText());
    }

    [Fact]
    public async Task ForaDaFolhaNaoEntraNosTotais()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        await CalculateAsync(sheet);
        await sheet.Browser.PutAsync($"{Runs}/{sheet.Run}/movements/{sheet.Employees[0]}",
            new { dependents = 0, offPayroll = true, offPayrollReason = "Desligada", entries = Array.Empty<object>() });

        var after = await Browser.JsonAsync(await sheet.Browser.GetAsync($"{Runs}/{sheet.Run}"));
        var row = after.GetProperty("items")[0];

        Assert.Equal("not_calculated", Text(row, "situation"));
        Assert.Equal(JsonValueKind.Null, row.GetProperty("calculationId").ValueKind);
        Assert.Equal((1, 0, 0, 0, 0, 1, 0), Tally(after));
        Assert.Equal(0m, after.GetProperty("totals").GetProperty("net").GetDecimal());
    }

    [Fact]
    public async Task NoMesDaSaidaMostraRescisaoSemValoresEDepoisImpedeQuemJaEstavaCalculado()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"), ("Bia", "52998224725", "2025-03-10"));
        var (ana, bia) = (sheet.Employees[0], sheet.Employees[1]);
        await CalculateAsync(sheet, employmentIds: [ana]);
        var calculation = await CalculationIdAsync(app);
        await sheet.Browser.PutAsync($"/payroll/calculations/{calculation}/check", new { });
        // A folha do teste é 01/2026.
        await TerminateAsync(sheet, ana, "2026-01-20");
        var exit = await Browser.JsonAsync(await sheet.Browser.GetAsync($"{Runs}/{sheet.Run}"));
        var memory = await MemoryAsync(sheet, calculation);
        var written = await sheet.Browser.PutAsync($"{Runs}/{sheet.Run}/movements/{ana}", new
        {
            dependents = 0, monthSalary = 1500m, monthSalaryReason = "Até o dia 20", offPayroll = false,
            entries = Array.Empty<object>()
        });
        var exitPreview = await sheet.Browser.PostAsync(
            "/payslips/preview", new { employeeId = ana, competence = "01/2026", paymentMonth = "01/2026", dependents = 0 });

        await TerminateAsync(sheet, ana, "2025-12-31");
        await TerminateAsync(sheet, bia, "2025-12-15");
        var after = await Browser.JsonAsync(await sheet.Browser.GetAsync($"{Runs}/{sheet.Run}"));
        var preview = await sheet.Browser.PostAsync(
            "/payslips/preview", new { employeeId = ana, competence = "01/2026", paymentMonth = "01/2026", dependents = 0 });
        var absent = await sheet.Browser.PutAsync($"{Runs}/{sheet.Run}/movements/{bia}",
            new { dependents = 0, offPayroll = false, entries = Array.Empty<object>() });
        var calculate = await Browser.JsonAsync(await CalculateAsync(sheet));

        var row = exit.GetProperty("items")[0];
        Assert.Equal("termination", Text(row, "situation"));
        Assert.Empty(Codes(row, "impediments"));
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null),
            (row.GetProperty("calculationId").ValueKind, row.GetProperty("totals").ValueKind));
        Assert.Equal(1, exit.GetProperty("counts").GetProperty("termination").GetInt32());
        Assert.Equal(0m, exit.GetProperty("totals").GetProperty("net").GetDecimal());
        await Refused(written, HttpStatusCode.Conflict, "payroll.employment_terminated");
        await Refused(exitPreview, HttpStatusCode.UnprocessableEntity, "payroll.termination_month_not_included");
        Assert.Equal(("outdated", false), (Text(memory, "status"), memory.GetProperty("checked").GetBoolean()));
        var kept = Assert.Single(after.GetProperty("items").EnumerateArray());
        Assert.Equal(ana, kept.GetProperty("employment").GetProperty("id").GetGuid());
        Assert.Equal("blocked", Text(kept, "situation"));
        Assert.Equal(["payroll.employment_terminated"], Codes(kept, "impediments"));
        Assert.Equal(calculation, kept.GetProperty("calculationId").GetGuid());
        Assert.Equal((1, 0, 0, 1, 0, 0, 0), Tally(after));
        await Refused(preview, HttpStatusCode.UnprocessableEntity, "payroll.competence_after_termination");
        await Refused(absent, HttpStatusCode.NotFound, "payroll.employment_not_in_run");
        Assert.Equal((0, 0, 1, 0), Counts(calculate));
    }

    private static async Task TerminateAsync(Sheet sheet, Guid employee, string date)
    {
        var history = await Browser.JsonAsync(
            await sheet.Browser.GetAsync($"/employees/{employee}/salary-history"));
        // Sem o campo da data, nada é removido nem registrado.
        var omitted = await sheet.Browser.PutAsync($"/employees/{employee}/termination",
            new { date, reason = "Pedido", version = Text(history, "version") });
        Assert.Equal(HttpStatusCode.BadRequest, omitted.StatusCode);
        var saved = await sheet.Browser.PutAsync($"/employees/{employee}/termination",
            new { terminationDate = date, reason = "Pedido", version = Text(history, "version") });
        saved.EnsureSuccessStatusCode();
    }

    private static (int, int, int, int, int, int, int) Tally(JsonElement sheet)
    {
        var counts = sheet.GetProperty("counts");
        int Of(string name) => counts.GetProperty(name).GetInt32();
        return (Of("lines"), Of("current"), Of("outdated"), Of("blocked"), Of("notCalculated"), Of("offPayroll"),
            Of("checked"));
    }

    private static List<string?> Codes(JsonElement row, string name) =>
        row.GetProperty(name).EnumerateArray().Select(item => Text(item, "code")).ToList();

    [Fact]
    public async Task HoleritesDaFolhaLeemOResultadoGravadoEMarcamOQueNaoPodeSerImpresso()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app,
            ("Ana", "12345678909", "2025-03-10"), ("Bia", "52998224725", "2025-03-10"),
            ("Caio", "11144477735", "2026-01-12"));
        var (ana, bia) = (sheet.Employees[0], sheet.Employees[1]);
        await sheet.Browser.PutAsync($"{Runs}/{sheet.Run}/movements/{ana}", new
        {
            dependents = 1,
            offPayroll = false,
            monthSalary = 3000m,
            monthSalaryReason = "Meio período",
            entries = new object[]
            {
                new { description = "Hora extra", type = "earning", amount = 500m, inss = true, irrf = true, fgts = true },
                new { description = "Vale", type = "deduction", amount = 100m, inss = false, irrf = false, fgts = false }
            }
        });
        await CalculateAsync(sheet);
        var id = (Guid)(await ValueAsync(
            app, $"SELECT id FROM payroll.calculations WHERE employment_id = '{ana}'"))!;
        await sheet.Browser.PutAsync($"/payroll/calculations/{id}/check", new { });
        await SaveMovementAsync(sheet, bia, dependents: 2);
        var path = $"{Runs}/{sheet.Run}/payslips";

        var all = await Browser.JsonAsync(await sheet.Browser.GetAsync(path));
        var items = all.GetProperty("items").EnumerateArray().ToList();

        Assert.Equal(("01/2026", "01/2026"), (Text(all, "competence"), Text(all, "paymentMonth")));
        Assert.Equal("Empresa Fictícia", Text(all.GetProperty("company"), "legalName"));
        Assert.Equal(["current", "outdated", "blocked"], items.Select(item => Text(item, "situation")));
        Assert.True(items[0].GetProperty("checked").GetBoolean());
        var payslip = items[0].GetProperty("payslip");
        Assert.Equal(id, payslip.GetProperty("calculationId").GetGuid());
        Assert.Equal((3000m, true, 1), (payslip.GetProperty("salary").GetDecimal(),
            payslip.GetProperty("monthSalaryInformed").GetBoolean(), payslip.GetProperty("dependents").GetInt32()));
        Assert.Equal(3500m, payslip.GetProperty("bases").GetProperty("fgts").GetDecimal());
        Assert.Equal(0.08m, payslip.GetProperty("fgtsRate").GetDecimal());
        Assert.Equal(280m, payslip.GetProperty("totals").GetProperty("fgts").GetDecimal());
        Assert.Equal(
            ["salary", "earning", "deduction", "inss", "irrf"],
            payslip.GetProperty("lines").EnumerateArray().Select(line => Text(line, "kind")));
        Assert.Equal("Hora extra", Text(payslip.GetProperty("lines")[1], "description"));
        Assert.False(payslip.GetProperty("tables")[0].GetProperty("officiallyVerified").GetBoolean());
        // O desatualizado vem com o resultado gravado, sem recalcular; o impedido vem sem holerite.
        Assert.Equal(0, items[1].GetProperty("payslip").GetProperty("dependents").GetInt32());
        Assert.Equal(JsonValueKind.Null, items[2].GetProperty("payslip").ValueKind);
        Assert.Equal(
            "payroll.movement.month_salary_required", Text(items[2].GetProperty("impediments")[0], "code"));
        // Os totais somam só o que pode ser impresso.
        Assert.Equal(
            payslip.GetProperty("totals").GetProperty("net").GetDecimal(),
            all.GetProperty("totals").GetProperty("net").GetDecimal());

        var one = await Browser.JsonAsync(await sheet.Browser.GetAsync($"{path}?employmentId={bia}"));
        Assert.Equal("Bia", Text(Assert.Single(one.GetProperty("items").EnumerateArray()).GetProperty("employment"), "name"));
        await Refused(
            await sheet.Browser.GetAsync($"{path}?employmentId={Guid.NewGuid()}"),
            HttpStatusCode.NotFound, "payroll.employment_not_in_run");
        Assert.Equal(2L, await ScalarAsync(app, "SELECT count(*) FROM payroll.calculations"));
    }

    [Fact]
    public async Task HoleritesDaFolhaTrazemOsMesmosAlertasEVinculosDaFolha()
    {
        await using var app = await ApiApp.StartAsync(database);
        // Readmissão: o vínculo antigo, desligado antes da competência e sem nada gravado, não é da folha.
        var sheet = await SheetAsync(app,
            ("Ana", "12345678909", "2024-03-10"), ("Ana", "12345678909", "2025-06-01"));
        var (old, current) = (sheet.Employees[0], sheet.Employees[1]);
        var listed = await Browser.JsonAsync(await sheet.Browser.GetAsync($"/employees?companyId={sheet.Company}"));
        var version = listed.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("id").GetGuid() == old).GetProperty("version").GetString();
        (await sheet.Browser.PutAsync(
            $"/employees/{old}/termination", new { terminationDate = "2025-05-31", reason = "Pedido", version }))
            .EnsureSuccessStatusCode();
        await CalculateAsync(sheet);
        var path = $"{Runs}/{sheet.Run}/payslips";

        var item = Assert.Single((await Browser.JsonAsync(await sheet.Browser.GetAsync(path)))
            .GetProperty("items").EnumerateArray());

        Assert.Equal(current, item.GetProperty("employment").GetProperty("id").GetGuid());
        Assert.Equal("current", Text(item, "situation"));
        Assert.Equal(
            ["payroll.movement.dependents_not_informed"],
            item.GetProperty("warnings").EnumerateArray().Select(warning => Text(warning, "code")));
        await Refused(
            await sheet.Browser.GetAsync($"{path}?employmentId={old}"),
            HttpStatusCode.NotFound, "payroll.employment_not_in_run");
    }

    [Fact]
    public async Task HoleritesDaFolhaExigemAsDuasPermissoesEOAlcance()
    {
        await using var app = await ApiApp.StartAsync(database);
        var sheet = await SheetAsync(app, ("Ana", "12345678909", "2025-03-10"));
        await CalculateAsync(sheet);
        var elsewhere = await CompanyAsync(sheet.Browser, "11222333000181");
        await AddUserAsync(app, "soFolha", CompanyScope.All(), PermissionCatalog.PayrollRunsView);
        await AddUserAsync(app, "soHolerite", CompanyScope.All(), PermissionCatalog.PayrollPayslipsView);
        await AddUserAsync(app, "outra", CompanyScope.Specific([CompanyId.From(elsewhere).Value]).Value,
            PermissionCatalog.PayrollRunsView, PermissionCatalog.PayrollPayslipsView);
        var path = $"{Runs}/{sheet.Run}/payslips";

        foreach (var user in new[] { "soFolha", "soHolerite" })
        {
            var browser = app.NewBrowser();
            await browser.LoginAsync(user);
            Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync(path)).StatusCode);
        }

        var outsider = app.NewBrowser();
        await outsider.LoginAsync("outra");
        await Refused(await outsider.GetAsync(path), HttpStatusCode.NotFound, "payroll.run.not_found");
    }

    private static async Task<JsonElement> MemoryAsync(Sheet sheet, Guid id) =>
        await Browser.JsonAsync(await sheet.Browser.GetAsync($"/payroll/calculations/{id}"));

    private static async Task<Guid> CalculationIdAsync(ApiApp app) => (Guid)(await ValueAsync(
        app, "SELECT id FROM payroll.calculations WHERE replaced_at_utc IS NULL"))!;

    private sealed record Sheet(Browser Browser, Guid Company, Guid Run, IReadOnlyList<Guid> Employees);

    private static async Task<Sheet> SheetAsync(
        ApiApp app, params (string Name, string Cpf, string Admission)[] people)
    {
        var browser = await app.SignedInAsync();
        var company = await CompanyAsync(browser, "12ABC34501DE35");
        var employees = new List<Guid>();
        foreach (var (name, cpf, admission) in people)
        {
            employees.Add(await HireAsync(browser, company, name, cpf, admission));
        }

        var run = (await Browser.JsonAsync(await browser.PostAsync(
            Runs, new { companyId = company, competence = "01/2026", paymentMonth = "01/2026" })))
            .GetProperty("id").GetGuid();
        return new Sheet(browser, company, run, employees);
    }

    private static Task<HttpResponseMessage> CalculateAsync(
        Sheet sheet, string? key = null, Guid[]? employmentIds = null) => sheet.Browser.PostAsync(
        $"{Runs}/{sheet.Run}/calculate",
        new { idempotencyKey = key ?? Guid.NewGuid().ToString(), employmentIds });

    private static async Task SaveMovementAsync(Sheet sheet, Guid employee, int dependents)
    {
        var response = await sheet.Browser.PutAsync(
            $"{Runs}/{sheet.Run}/movements/{employee}",
            new { dependents, offPayroll = false, entries = Array.Empty<object>() });
        response.EnsureSuccessStatusCode();
    }

    private static (int, int, int, int) Counts(JsonElement summary) => (
        summary.GetProperty("calculated").GetInt32(), summary.GetProperty("unchanged").GetInt32(),
        summary.GetProperty("blocked").GetInt32(), summary.GetProperty("offPayroll").GetInt32());

    private static async Task Refused(HttpResponseMessage response, HttpStatusCode status, string code) =>
        Assert.Equal((status, code), (response.StatusCode, Text(await Browser.JsonAsync(response), "code")));

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();

    private static Task<string> StateAsync(ApiApp app) =>
        TextAsync(app, "SELECT lower(state) FROM payroll.runs");

    // Alarga a janela entre gravar o job e concluir o cálculo.
    private static Task SlowInsertsAsync(ApiApp app, int seconds) =>
        PostgreSql.ExecuteAsync(app.ConnectionString, $$"""
            CREATE FUNCTION slow_insert() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                PERFORM pg_sleep({{seconds}});
                RETURN NEW;
            END $$;
            CREATE TRIGGER slow_insert BEFORE INSERT ON payroll.calculations
                FOR EACH ROW EXECUTE FUNCTION slow_insert();
            """);

    private static async Task WaitAsync(ApiApp app, string sql, long expected)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (await ScalarAsync(app, sql) == expected)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"Timed out waiting for: {sql}");
    }

    private static async Task<long> ScalarAsync(ApiApp app, string sql) => (long)(await ValueAsync(app, sql))!;

    private static async Task<string> TextAsync(ApiApp app, string sql) => (string)(await ValueAsync(app, sql))!;

    private static async Task<object?> ValueAsync(ApiApp app, string sql)
    {
        await using var connection = new NpgsqlConnection(app.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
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
