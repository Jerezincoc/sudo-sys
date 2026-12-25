using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using SudoSys.Api;
using SudoSys.Api.Commands;
using SudoSys.Api.Endpoints;
using SudoSys.Api.Security;
using SudoSys.Identity.Infrastructure;
using SudoSys.Payroll.Infrastructure;
using SudoSys.Registry.Infrastructure;
using SudoSys.SharedKernel;

// Verbos de linha de comando (backup e restore pedem o arquivo); o resto dos argumentos é configuração.
var command = args.FirstOrDefault() is "migrate" or RecoverPasswordCommand.Name
    or BackupCommands.Backup or BackupCommands.Restore ? args[0] : null;
var file = command is BackupCommands.Backup or BackupCommands.Restore ? args.ElementAtOrDefault(1) : null;
if (command is BackupCommands.Backup or BackupCommands.Restore && (file is null || file.StartsWith('-')))
{
    Console.Error.WriteLine($"Uso: {command} <arquivo>");
    return 2;
}

var builder = WebApplication.CreateBuilder(command is null ? args : args[(file is null ? 1 : 2)..]);

var connectionString = builder.Configuration.GetConnectionString("SudoSys")
    ?? throw new InvalidOperationException("Set the ConnectionStrings__SudoSys environment variable.");

// O appsettings é lido da pasta corrente: rodando de outra, o filtro de Host não pode sumir (DNS rebinding).
if (string.IsNullOrWhiteSpace(builder.Configuration["AllowedHosts"]))
{
    builder.Configuration["AllowedHosts"] = "localhost;127.0.0.1;[::1]";
}

// Só localhost por padrão (OD-007).
if (string.IsNullOrWhiteSpace(builder.Configuration["urls"]))
{
    builder.WebHost.UseUrls("http://localhost:5140");
}

builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 64 * 1024);

builder.Services.AddHealthChecks();
builder.Services.AddProblemDetails();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ITenantContext, HttpTenantContext>();
builder.Services.AddIdentityPersistence(connectionString).AddIdentityAuthentication();
builder.Services.AddRegistry(connectionString);
builder.Services.AddPayroll(connectionString);
builder.Services.AddSudoRateLimits(builder.Configuration);
builder.Services.AddSingleton(services => new SymmetricSecurityKey(SigningKey.Load(
    Environment.GetEnvironmentVariable(SigningKey.Variable),
    () => services.GetRequiredService<IConfiguration>()["SudoSys:DataDirectory"] is { } custom
        ? SigningKey.CustomDirectory(
            custom, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), OperatingSystem.IsWindows())
        : SigningKey.DefaultDirectory())));
builder.Services.AddSingleton<AccessTokens>();
builder.Services.AddSingleton<SetupCode>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<AccessTokens>((options, tokens) => tokens.Configure(options));
// Falha fechada: rota sem regra própria exige autenticação.
builder.Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

var app = builder.Build();

if (command == "migrate")
{
    await DatabaseMigrator.MigrateAsync(app.Services);
    Console.WriteLine("Banco atualizado.");
    return 0;
}

if (command == RecoverPasswordCommand.Name)
{
    return await RecoverPasswordCommand.RunAsync(app.Services);
}

if (file is not null)
{
    return await BackupCommands.RunAsync(app.Services, command!, file, connectionString);
}

// Chave curta ou ilegível impede subir, em vez de falhar no primeiro login.
app.Services.GetRequiredService<SymmetricSecurityKey>();

if (app.Environment.IsDevelopment())
{
    await DatabaseMigrator.MigrateAsync(app.Services);
}

app.UseExceptionHandler(errors => errors.Run(http =>
    Problems.Write(http, StatusCodes.Status500InternalServerError, "internal_error")));
app.Use((http, next) =>
{
    // Respostas têm dados pessoais e tokens.
    http.Response.Headers.CacheControl = "no-store";
    WebUi.AddSecurityHeaders(http.Response.Headers);
    return next(http);
});
app.UseTlsOutsideLoopback();
app.UseCsrfProtection(builder.Configuration.GetSection("SudoSys:AllowedOrigins").Get<string[]>() ?? []);
app.UseWebUiFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapSetup();
app.MapAuth();
app.MapRegistry();
app.MapEmployeeImport();
app.MapUserAdministration();
app.MapPayroll();
app.MapPayrollRuns();
app.MapPayrollCalculations();
app.MapRubrics();
app.MapWebUiFallback();

await SetupCode.AnnounceIfNeededAsync(app.Services, Console.Out);
await app.RunAsync();
return 0;
