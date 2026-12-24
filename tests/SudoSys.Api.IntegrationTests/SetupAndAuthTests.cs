using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SudoSys.Api.Security;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class SetupAndAuthTests(PostgreSql database)
{
    [Fact]
    public async Task SetupRunsOnceAndShowsTheRecoveryCode()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = app.NewBrowser();
        Assert.True((await Browser.JsonAsync(await browser.GetAsync("/setup/status"))).GetProperty("setupRequired").GetBoolean());

        var first = await browser.SetUpAsync();
        var second = await browser.SetUpAsync();

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(39, (await Browser.JsonAsync(first)).GetProperty("recoveryCode").GetString()!.Length);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.False((await Browser.JsonAsync(await browser.GetAsync("/setup/status"))).GetProperty("setupRequired").GetBoolean());
    }

    [Fact]
    public async Task SetupNeedsTheCodePrintedOnTheConsole()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = app.NewBrowser();
        var code = browser.SetupCode!;

        foreach (var wrong in new[] { null, string.Empty, "AAAA-AAAA-AAAA-AAAA-AAAA", code[..^1] })
        {
            browser.SetupCode = wrong;
            Assert.Equal("setup.invalid_code", await CodeAsync(await browser.SetUpAsync(), HttpStatusCode.Forbidden));
        }

        // Aceita o código digitado em minúsculas e sem hífens; senha recusada não o gasta.
        browser.SetupCode = code.Replace("-", string.Empty).ToLowerInvariant();
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.SetUpAsync("curta")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await browser.SetUpAsync()).StatusCode);
        Assert.False(app.Services.GetRequiredService<SetupCode>().Matches(code));
        Assert.DoesNotContain(code, string.Join('\n', app.Logs), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetupIsRefusedFromOutsideTheMachine()
    {
        await using var app = await ApiApp.StartAsync(database);
        // HTTPS para passar pela exigência de TLS e chegar à regra do setup.
        var remote = app.NewBrowser("https://localhost");
        remote.RemoteIp = "192.168.0.10";

        var overTls = await remote.SetUpAsync();
        var plain = app.NewBrowser();
        plain.RemoteIp = "192.168.0.10";
        var overHttp = await plain.GetAsync("/setup/status");

        Assert.Equal("setup.loopback_only", await CodeAsync(overTls, HttpStatusCode.Forbidden));
        Assert.Equal("transport.tls_required", await CodeAsync(overHttp, HttpStatusCode.Forbidden));
        Assert.True((await Browser.JsonAsync(await app.NewBrowser().GetAsync("/setup/status")))
            .GetProperty("setupRequired").GetBoolean());
    }

    [Fact]
    public async Task ForeignHostNamesAreRefused()
    {
        await using var app = await ApiApp.StartAsync(database);

        var response = await app.NewBrowser("http://atacante.example").SetUpAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task LoginMeRefreshAndLogout()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = app.NewBrowser();
        await browser.SetUpAsync();

        var login = await browser.LoginAsync("MASTER");
        var cookie = browser.SetCookie!.ToLowerInvariant();
        var me = await Browser.JsonAsync(await browser.GetAsync("/me"));

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(900, (await Browser.JsonAsync(login)).GetProperty("expiresIn").GetInt32());
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("path=/auth", cookie);
        Assert.DoesNotContain("secure", cookie);
        Assert.Equal("master", me.GetProperty("userName").GetString());
        Assert.Equal(18, me.GetProperty("permissions").GetArrayLength());
        Assert.True(me.GetProperty("companyScope").GetProperty("all").GetBoolean());

        var claims = new JsonWebToken(browser.AccessToken).Claims.Select(claim => claim.Type).Order(StringComparer.Ordinal);
        Assert.Equal(["aud", "exp", "iss", "office", "sid", "sub"], claims);

        var oldCookie = browser.Cookie;
        var refresh = await browser.PostAsync("/auth/refresh");
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        Assert.NotEqual(oldCookie, browser.Cookie);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/me")).StatusCode);

        var current = browser.Cookie;
        var logout = await browser.PostAsync("/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Null(browser.Cookie);
        // O access token ainda não venceu, mas a sessão foi revogada.
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/me")).StatusCode);
        browser.Cookie = current;
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync("/auth/refresh")).StatusCode);
    }

    [Fact]
    public async Task ReusedRefreshTokenRevokesTheSession()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var stolen = browser.Cookie;
        await browser.PostAsync("/auth/refresh");

        var thief = app.NewBrowser();
        thief.Cookie = stolen;

        Assert.Equal(HttpStatusCode.Unauthorized, (await thief.PostAsync("/auth/refresh")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/me")).StatusCode);
    }

    [Fact]
    public async Task SecureCookieOverHttps()
    {
        await using var app = await ApiApp.StartAsync(database);
        await app.NewBrowser().SetUpAsync();
        var browser = app.NewBrowser("https://localhost");

        await browser.LoginAsync();

        Assert.Contains("secure", browser.SetCookie!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LoginErrorsAreAllTheSame()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = app.NewBrowser();
        var beforeSetup = await browser.LoginAsync();
        await browser.SetUpAsync();

        var responses = new[]
        {
            beforeSetup,
            await browser.LoginAsync(password: "senha-errada-123"),
            await browser.LoginAsync("ninguem"),
            await browser.LoginAsync("a\u0000b"),
            await browser.LoginAsync(password: new string('x', 2000)),
            await browser.PostAsync("/auth/login", new { })
        };

        var bodies = new HashSet<string>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            var json = await Browser.JsonAsync(response);
            bodies.Add($"{json.GetProperty("code")}|{json.GetProperty("detail")}");
        }

        Assert.Single(bodies);
    }

    [Fact]
    public async Task TamperedExpiredAndForeignTokensAreRefused()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        var token = browser.AccessToken!;
        var parts = token.Split('.');
        var payload = JsonSerializer.Deserialize<Dictionary<string, object>>(Base64UrlEncoder.Decode(parts[1]))!;
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(
            (await File.ReadAllTextAsync(Path.Combine(app.DataDirectory, SigningKey.FileName))).Trim()));

        string Sign(SymmetricSecurityKey signingKey, string algorithm, Action<Dictionary<string, object>> change)
        {
            var claims = new Dictionary<string, object>(payload);
            change(claims);
            return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(
                JsonSerializer.Serialize(claims), new SigningCredentials(signingKey, algorithm));
        }

        async Task<HttpStatusCode> StatusAsync(string value)
        {
            browser.AccessToken = value;
            return (await browser.GetAsync("/me")).StatusCode;
        }

        // Controle: assinado com a chave certa e sem mudança, vale.
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(Sign(key, SecurityAlgorithms.HmacSha256, _ => { })));
        var otherKey = new SymmetricSecurityKey(new byte[64]);
        var forged = new[]
        {
            $"{parts[0]}.{Base64UrlEncoder.Encode("{\"sub\":\"x\"}")}.{parts[2]}",
            $"{Base64UrlEncoder.Encode("{\"alg\":\"none\"}")}.{parts[1]}.",
            Sign(otherKey, SecurityAlgorithms.HmacSha256, _ => { }),
            Sign(key, SecurityAlgorithms.HmacSha512, _ => { }),
            Sign(key, SecurityAlgorithms.HmacSha256, claims => claims["iss"] = "outro"),
            Sign(key, SecurityAlgorithms.HmacSha256, claims => claims["aud"] = "outro"),
            Sign(key, SecurityAlgorithms.HmacSha256, claims => claims.Remove("exp")),
            Sign(key, SecurityAlgorithms.HmacSha256, claims => claims["office"] = Guid.NewGuid().ToString("N")),
            Sign(key, SecurityAlgorithms.HmacSha256, claims => claims["sub"] = Guid.NewGuid().ToString("N")),
            Sign(key, SecurityAlgorithms.HmacSha256, claims => claims["sid"] = Guid.NewGuid().ToString("N"))
        };
        foreach (var value in forged)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(value));
        }

        app.Time.Offset = TimeSpan.FromMinutes(16);
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(token));
    }

    [Fact]
    public async Task UnsafeRequestsNeedTheCsrfHeaderAndAKnownOrigin()
    {
        await using var app = await ApiApp.StartAsync(database, ("SudoSys:AllowedOrigins:0", "http://localhost:5173"));
        var browser = await app.SignedInAsync();

        browser.SendCsrfHeader = false;
        Assert.Equal("csrf.rejected", await CodeAsync(await browser.PostAsync("/auth/refresh"), HttpStatusCode.Forbidden));
        Assert.Equal("csrf.rejected", await CodeAsync(await browser.PostAsync("/auth/logout"), HttpStatusCode.Forbidden));
        browser.SendCsrfHeader = true;
        foreach (var origin in new[] { "http://atacante.example", "null", "http://localhost:9999" })
        {
            browser.Origin = origin;
            Assert.Equal("csrf.rejected", await CodeAsync(await browser.PostAsync("/auth/refresh"), HttpStatusCode.Forbidden));
        }

        browser.Origin = "http://localhost";
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync("/auth/refresh")).StatusCode);
        browser.Origin = "http://localhost:5173";
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync("/auth/refresh")).StatusCode);
    }

    [Theory]
    [InlineData("/auth/login")]
    [InlineData("/auth/password")]
    [InlineData("/setup")]
    [InlineData("/auth/refresh")]
    [InlineData("/auth/logout")]
    public async Task RoutesAreRateLimited(string path)
    {
        await using var app = await ApiApp.StartAsync(
            database, ("SudoSys:RateLimit:CredentialsPerMinute", "3"), ("SudoSys:RateLimit:SessionPerMinute", "3"));
        var browser = app.NewBrowser();
        var statuses = new List<HttpStatusCode>();
        for (var request = 0; request < 4; request++)
        {
            statuses.Add((await browser.PostAsync(path, new { })).StatusCode);
        }

        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuses.Take(3));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[3]);
        // Outra origem tem a sua própria cota.
        browser.RemoteIp = "::1";
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await browser.PostAsync(path, new { })).StatusCode);
    }

    [Fact]
    public async Task ChangingThePasswordEndsEverySession()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = await app.SignedInAsync();
        object Change(string current, string next) =>
            new { userName = "master", currentPassword = current, newPassword = next };

        var wrong = await browser.PostAsync("/auth/password", Change("senha-errada-123", "nova-senha-segura-2"));
        var weak = await browser.PostAsync("/auth/password", Change(ApiApp.Password, "curta"));
        var changed = await browser.PostAsync("/auth/password", Change(ApiApp.Password, "nova-senha-segura-2"));

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("auth.password_too_short", await CodeAsync(weak, HttpStatusCode.BadRequest));
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.LoginAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync(password: "nova-senha-segura-2")).StatusCode);
    }

    [Fact]
    public async Task SecretsNeverReachTheLogs()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = app.NewBrowser();
        var code = (await Browser.JsonAsync(await browser.SetUpAsync())).GetProperty("recoveryCode").GetString()!;
        await browser.LoginAsync(password: "senha-errada-123");
        await browser.LoginAsync();
        var access = browser.AccessToken!;
        var refresh = browser.Cookie!.Split('=')[1];
        await browser.GetAsync("/me");
        await browser.PostAsync("/auth/refresh");
        await browser.PostAsync("/auth/password", new
        {
            userName = "master",
            currentPassword = ApiApp.Password,
            newPassword = "nova-senha-segura-2"
        });

        Assert.NotEmpty(app.Logs);
        var logs = string.Join('\n', app.Logs);
        foreach (var secret in new[] { ApiApp.Password, "senha-errada-123", "nova-senha-segura-2", code, access, refresh })
        {
            Assert.DoesNotContain(secret, logs, StringComparison.Ordinal);
            Assert.DoesNotContain(Uri.EscapeDataString(secret), logs, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task HealthStaysOpenAndOtherRoutesNeedAuthentication()
    {
        await using var app = await ApiApp.StartAsync(database);
        var browser = app.NewBrowser();

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/health")).StatusCode);
        foreach (var path in new[] { "/me", "/companies", "/employees" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync(path)).StatusCode);
        }
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await Browser.JsonAsync(response)).GetProperty("code").GetString();
    }
}
