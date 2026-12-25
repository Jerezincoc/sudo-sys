using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using SudoSys.Api.Commands;
using SudoSys.Api.Security;

namespace SudoSys.Api.IntegrationTests;

internal sealed class MutableTime : TimeProvider
{
    public TimeSpan Offset { get; set; }

    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
}

/// <summary>A API real sobre um banco temporário. O IP de origem vem de um header só dos testes.</summary>
internal sealed class ApiApp : WebApplicationFactory<Program>, ILoggerProvider
{
    public const string RemoteIpHeader = "X-Test-Remote-Ip";
    public const string Password = "senha-do-master-1";
    public const string LogSql = "Tests:LogSql";
    public const string LogAuthorization = "Tests:LogAuthorization";
    public const string RealServer = "Tests:RealServer";

    private readonly Dictionary<string, string> _settings;

    private ApiApp(string connectionString, Dictionary<string, string> settings)
    {
        ConnectionString = connectionString;
        _settings = settings;
    }

    public string ConnectionString { get; }

    public string DataDirectory => _settings["SudoSys:DataDirectory"];

    public MutableTime Time { get; } = new();

    public ConcurrentQueue<string> Logs { get; } = new();

    public static async Task<ApiApp> StartAsync(PostgreSql database, params (string Key, string Value)[] settings)
    {
        var connectionString = await database.CreateEmptyDatabaseAsync();
        var values = new Dictionary<string, string>
        {
            ["ConnectionStrings:SudoSys"] = connectionString,
            ["SudoSys:DataDirectory"] = Directory.CreateTempSubdirectory("sudosys-test-").FullName,
            ["SudoSys:RateLimit:CredentialsPerMinute"] = "1000",
            ["SudoSys:RateLimit:SessionPerMinute"] = "1000",
            ["SudoSys:RateLimit:ImportPerMinute"] = "1000"
        };
        foreach (var (key, value) in settings)
        {
            values[key] = value;
        }

        var app = new ApiApp(connectionString, values);
        // Os limites de tamanho do corpo só existem no servidor real, não no de teste.
        if (values.ContainsKey(RealServer))
        {
            app.UseKestrel(0);
        }

        await DatabaseMigrator.MigrateAsync(app.Services);
        return app;
    }

    public Browser NewBrowser(string baseAddress = "http://localhost") => new(CreateClient(
        new WebApplicationFactoryClientOptions
        {
            BaseAddress = _settings.ContainsKey(RealServer) ? ClientOptions.BaseAddress : new Uri(baseAddress),
            HandleCookies = false,
            AllowAutoRedirect = false
        }))
    {
        SetupCode = Services.GetRequiredService<SetupCode>().Value
    };

    /// <summary>Faz o primeiro acesso e devolve um cliente já autenticado.</summary>
    public async Task<Browser> SignedInAsync()
    {
        var browser = NewBrowser();
        using var setup = await browser.SetUpAsync();
        setup.EnsureSuccessStatusCode();
        using var login = await browser.LoginAsync();
        login.EnsureSuccessStatusCode();
        return browser;
    }

    public ILogger CreateLogger(string categoryName) => new Capture(Logs);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddFilter((_, _) => true)
            .AddProvider(this));
        // O appsettings esconde o SQL; o teste que conta consultas pede para vê-lo.
        if (_settings.ContainsKey(LogSql))
        {
            builder.ConfigureLogging(logging => logging.AddFilter<ApiApp>(
                "Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Information));
        }

        if (_settings.ContainsKey(LogAuthorization))
        {
            builder.ConfigureLogging(logging => logging.AddFilter<ApiApp>(
                "Microsoft.AspNetCore.Authorization", LogLevel.Debug));
        }

        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton<IStartupFilter, RemoteIpFilter>();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
        {
            return;
        }

        // Cada teste usa um banco próprio: conexões ociosas no pool esgotariam o limite do PostgreSQL.
        using (var connection = new NpgsqlConnection(ConnectionString))
        {
            NpgsqlConnection.ClearPool(connection);
        }

        if (Directory.Exists(DataDirectory))
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
    }

    private sealed class RemoteIpFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((http, following) =>
            {
                var header = http.Request.Headers[RemoteIpHeader].ToString();
                http.Connection.RemoteIpAddress = header.Length == 0 ? IPAddress.Loopback : IPAddress.Parse(header);
                return following(http);
            });
            next(app);
        };
    }

    private sealed class Capture(ConcurrentQueue<string> logs) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            logs.Enqueue($"{formatter(state, exception)} {exception}");
    }
}

/// <summary>Faz o papel da tela: guarda o cookie e o access token e manda o header de CSRF.</summary>
internal sealed class Browser(HttpClient client)
{
    public string? Cookie { get; set; }

    public string? SetCookie { get; private set; }

    public string? AccessToken { get; set; }

    /// <summary>O código que a API imprime no console antes do primeiro acesso.</summary>
    public string? SetupCode { get; set; }

    public bool SendCsrfHeader { get; set; } = true;

    public string? Origin { get; set; }

    public string? RemoteIp { get; set; }

    public Task<HttpResponseMessage> SetUpAsync(string password = ApiApp.Password) =>
        PostAsync("/setup", new { userName = "master", displayName = "Master", password, setupCode = SetupCode });

    public Task<HttpResponseMessage> LoginAsync(string userName = "master", string password = ApiApp.Password) =>
        PostAsync("/auth/login", new { userName, password });

    public Task<HttpResponseMessage> PostAsync(string path, object? body = null) =>
        SendAsync(HttpMethod.Post, path, body);

    public Task<HttpResponseMessage> PostCsvAsync(string path, string csv) =>
        SendAsync(HttpMethod.Post, path, new StringContent(csv, System.Text.Encoding.UTF8, "text/csv"));

    public Task<HttpResponseMessage> PostContentAsync(string path, HttpContent content, bool chunked) =>
        SendAsync(HttpMethod.Post, path, content, chunked);

    public Task<HttpResponseMessage> PutAsync(string path, object body) => SendAsync(HttpMethod.Put, path, body);

    public Task<HttpResponseMessage> DeleteAsync(string path) => SendAsync(HttpMethod.Delete, path, null);

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(HttpMethod.Get, path, null);

    public static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body, bool chunked = false)
    {
        using var request = new HttpRequestMessage(method, path);
        request.Headers.TransferEncodingChunked = chunked ? true : null;
        if (body is not null)
        {
            request.Content = body as HttpContent ?? JsonContent.Create(body);
        }

        if (SendCsrfHeader)
        {
            request.Headers.Add("X-SudoSys-Csrf", "1");
        }

        if (Origin is not null)
        {
            request.Headers.Add("Origin", Origin);
        }

        if (RemoteIp is not null)
        {
            request.Headers.Add(ApiApp.RemoteIpHeader, RemoteIp);
        }

        if (Cookie is not null)
        {
            request.Headers.Add("Cookie", Cookie);
        }

        if (AccessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", AccessToken);
        }

        var response = await client.SendAsync(request);
        await response.Content.LoadIntoBufferAsync();
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            SetCookie = cookies.Single();
            var pair = SetCookie.Split(';')[0];
            Cookie = pair.EndsWith('=') ? null : pair;
        }

        if (response.IsSuccessStatusCode && path is "/auth/login" or "/auth/refresh")
        {
            AccessToken = (await JsonAsync(response)).GetProperty("accessToken").GetString();
        }

        return response;
    }
}
