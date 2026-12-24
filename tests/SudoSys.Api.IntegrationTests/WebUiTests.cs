using System.Net;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class WebUiTests(PostgreSql database)
{
    [Fact]
    public async Task SemAllowedHostsSoAceitaLocalhost()
    {
        await using var app = await ApiApp.StartAsync(database, ("AllowedHosts", ""));
        var local = app.CreateClient();
        var other = app.CreateClient(new() { BaseAddress = new Uri("http://evil.example") });

        Assert.Equal(System.Net.HttpStatusCode.OK, (await local.GetAsync("/health")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await other.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task ServesTheScreenWithoutSwallowingApiRoutes()
    {
        var root = Directory.CreateTempSubdirectory("sudosys-ui-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root, "index.html"), "<!doctype html><title>tela</title>");
            Directory.CreateDirectory(Path.Combine(root, "assets"));
            await File.WriteAllTextAsync(Path.Combine(root, "assets", "app.js"), "// tela");
            await using var app = await ApiApp.StartAsync(database, ("webroot", root));
            var browser = app.NewBrowser();

            foreach (var path in new[] { "/", "/qualquer/endereco" })
            {
                using var page = await browser.GetAsync(path);
                Assert.Equal(HttpStatusCode.OK, page.StatusCode);
                Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
                Assert.Contains("default-src 'self'", page.Headers.GetValues("Content-Security-Policy").Single());
                Assert.Equal("DENY", page.Headers.GetValues("X-Frame-Options").Single());
            }

            using var script = await browser.GetAsync("/assets/app.js");
            Assert.Equal(HttpStatusCode.OK, script.StatusCode);
            Assert.True(script.Headers.CacheControl?.MaxAge > TimeSpan.FromDays(300));

            foreach (var path in new[] { "/me", "/payslips/preview", "/payroll/runs", "/payroll/x", "/companies", "/companies/x", "/employees", "/auth/x", "/assets/nada.js" })
            {
                using var api = await browser.GetAsync(path);
                Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
            }

            using var status = await browser.GetAsync("/setup/status");
            Assert.Equal("application/json", status.Content.Headers.ContentType?.MediaType);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
