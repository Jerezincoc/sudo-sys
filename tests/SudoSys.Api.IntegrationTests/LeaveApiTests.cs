using System.Net;
using System.Text.Json;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class LeaveApiTests(PostgreSql database)
{
    [Fact]
    public async Task RegistraCorrigeECancelaFeriasComTrilhaNoHistoricoDoEmpregado()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, employee) = await TerminationTests.HireAsync(browser, "2024-03-01");
        var path = $"/employees/{employee.GetProperty("id").GetGuid()}/leaves";

        var created = await browser.PostAsync(path, Vacation("2025-04-01", "2025-04-20", Version(employee)));
        var list = await Browser.JsonAsync(created);
        var item = $"{path}/{list.GetProperty("items")[0].GetProperty("id").GetGuid()}";
        var stale = await browser.PostAsync(path, Vacation("2025-06-01", "2025-06-05", Version(employee)));
        var changed = await Browser.JsonAsync(
            await browser.PutAsync(item, Vacation("2025-04-01", "2025-04-30", Version(list))));
        var cancelled = await Browser.JsonAsync(await browser.PostAsync(
            $"{item}/cancel", new { reason = "Adiadas", version = Version(changed) }));
        var read = await Browser.JsonAsync(await browser.GetAsync(path));
        var trail = await Browser.JsonAsync(await browser.GetAsync(
            $"/employees/{employee.GetProperty("id").GetGuid()}/history?pageSize=100"));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(20, list.GetProperty("items")[0].GetProperty("days").GetInt32());
        Assert.Equal(30, changed.GetProperty("items")[0].GetProperty("days").GetInt32());
        Assert.Equal("Adiadas", cancelled.GetProperty("items")[0].GetProperty("cancellationReason").GetString());
        Assert.Equal(Version(cancelled), Version(read));
        var fields = trail.GetProperty("items").EnumerateArray()
            .Where(entry => entry.GetProperty("recordType").GetString() == "leave")
            .Select(entry => (entry.GetProperty("operation").GetString(), entry.GetProperty("field").GetString()))
            .ToList();
        Assert.Contains(("created", "startDate"), fields);
        Assert.Contains(("updated", "endDate"), fields);
        Assert.Contains(("updated", "cancellationReason"), fields);
    }

    [Fact]
    public async Task RecusaSobreposicaoELancamentoDesconhecido()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var (_, employee) = await TerminationTests.HireAsync(browser, "2024-03-01");
        var path = $"/employees/{employee.GetProperty("id").GetGuid()}/leaves";
        var list = await Browser.JsonAsync(
            await browser.PostAsync(path, Vacation("2025-04-01", "2025-04-10", Version(employee))));

        var overlap = await browser.PostAsync(path, Vacation("2025-04-10", "2025-04-12", Version(list)));
        var unknown = await browser.PutAsync(
            $"{path}/{Guid.NewGuid()}", Vacation("2025-05-01", "2025-05-02", Version(list)));

        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        Assert.Equal("leave.overlap", (await Browser.JsonAsync(overlap)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    private static object Vacation(string start, string end, string? version) => new
    {
        reason = "15", startDate = start, endDate = end,
        acquisitionStart = "2024-03-01", acquisitionEnd = "2025-02-28", version
    };

    private static string? Version(JsonElement element) => element.GetProperty("version").GetString();
}
