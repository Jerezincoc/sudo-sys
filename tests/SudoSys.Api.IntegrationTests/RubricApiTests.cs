using System.Net;
using System.Text.Json;
using Npgsql;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class RubricApiTests(PostgreSql database)
{
    private const string Rubrics = "/payroll/rubrics";

    [Fact]
    public async Task CadastraVersionaPorVigenciaESimula()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();

        var created = await browser.PostAsync(Rubrics, Body(50, "HE 50%", "sh * fator * ref", "01/2026"));
        var rubric = await Browser.JsonAsync(created);
        var id = rubric.GetProperty("id").GetGuid();
        var changed = await browser.PostAsync(
            $"{Rubrics}/{id}/versions", Body(50, "HE 60%", "SH*FATOR*REF", "03/2026", factor: 1.6m, revision: 1));
        var stale = await browser.PostAsync(
            $"{Rubrics}/{id}/versions", Body(50, "HE 70%", "SH*FATOR*REF", "04/2026", factor: 1.7m, revision: 1));
        var repeated = await browser.PostAsync(Rubrics, Body(50, "Outra", "SB", "01/2026"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("SH*FATOR*REF", rubric.GetProperty("versions")[0].GetProperty("formula").GetString());
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("payroll.rubric.version_conflict", await CodeAsync(stale));
        Assert.Equal("payroll.rubric.code_exists", await CodeAsync(repeated));
        Assert.Equal("HE 50%", await NameInAsync(browser, "02/2026"));
        Assert.Equal("HE 60%", await NameInAsync(browser, "03/2026"));

        var simulated = await Browser.JsonAsync(await browser.PostAsync($"{Rubrics}/simulate", new
        {
            competence = "02/2026",
            paymentMonth = "02/2026",
            salary = 2200m,
            dependents = 0,
            monthlyHours = 220m,
            launches = new[] { new { code = 50, reference = 10m } },
        }));

        Assert.Equal(150m, simulated.GetProperty("lines")[0].GetProperty("amount").GetDecimal());
        Assert.Equal(2350m, simulated.GetProperty("earnings").GetDecimal());
        Assert.Equal(188m, simulated.GetProperty("fgts").GetDecimal());

        var variables = await Browser.JsonAsync(await browser.GetAsync($"{Rubrics}/variables"));
        Assert.Contains(
            variables.GetProperty("items").EnumerateArray(), item => item.GetProperty("name").GetString() == "SB");
    }

    [Fact]
    public async Task RecusaFormulaErradaECicloEmQualquerVigencia()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();

        var syntax = await browser.PostAsync(Rubrics, Body(1, "A", "SB*1.5", "01/2026"));
        var unknown = await browser.PostAsync(Rubrics, Body(1, "A", "V(9)", "01/2026"));
        Assert.True((await browser.PostAsync(Rubrics, Body(1, "A", "100", "01/2026"))).IsSuccessStatusCode);
        var second = await Browser.JsonAsync(await browser.PostAsync(Rubrics, Body(2, "B", "V(1)", "03/2026")));
        // Antes de 03/2026 não há ciclo; a partir dela, 1 -> 2 -> 1.
        var cycle = await browser.PostAsync(
            $"{Rubrics}/{await IdAsync(browser, 1)}/versions", Body(1, "A", "V(2)", "03/2026", revision: 1));
        // A rubrica 2 não existe em 02/2026.
        var early = await browser.PostAsync(
            $"{Rubrics}/{await IdAsync(browser, 1)}/versions", Body(1, "A", "V(2)", "02/2026", revision: 1));
        var number = await browser.PostAsync(Rubrics, Body(3, "C", "100", "01/2026") with { Type = "7" });

        Assert.Equal("payroll.formula.decimal_point", await CodeAsync(syntax));
        Assert.Equal("payroll.rubric.unknown_reference", await CodeAsync(unknown));
        Assert.Equal(2, second.GetProperty("code").GetInt32());
        Assert.Equal("payroll.rubric.cycle", await CodeAsync(cycle));
        Assert.Equal("payroll.rubric.unknown_reference", await CodeAsync(early));
        Assert.Equal("payroll.rubric.type_invalid", await CodeAsync(number));
    }

    [Fact]
    public async Task OBancoRecusaReescreverDefinicao()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        await browser.PostAsync(Rubrics, Body(1, "A", "100", "01/2026"));

        var failure = await Assert.ThrowsAsync<PostgresException>(() => PostgreSql.ExecuteAsync(
            app.ConnectionString, "UPDATE payroll.rubric_versions SET formula = '999'"));

        Assert.Contains("append-only", failure.MessageText, StringComparison.Ordinal);
    }

    private sealed record Rubric(
        int Code, string Name, string Formula, string EffectiveFrom, decimal Factor, int Revision,
        string Type = "earning", string Input = "hours", string Class = "overtime", bool Inss = true,
        bool Irrf = true, bool Fgts = true, string VacationAverage = "none");

    private static Rubric Body(
        int code, string name, string formula, string effectiveFrom, decimal factor = 1.5m, int revision = 0) =>
        new(code, name, formula, effectiveFrom, factor, revision);

    private static async Task<string?> NameInAsync(Browser browser, string competence)
    {
        var list = await Browser.JsonAsync(await browser.GetAsync($"{Rubrics}?competence={competence}"));
        return list.GetProperty("items")[0].GetProperty("current").GetProperty("name").GetString();
    }

    private static async Task<Guid> IdAsync(Browser browser, int code)
    {
        var list = await Browser.JsonAsync(await browser.GetAsync(Rubrics));
        return list.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("code").GetInt32() == code).GetProperty("id").GetGuid();
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response) =>
        (await Browser.JsonAsync(response)).GetProperty("code").GetString();
}
