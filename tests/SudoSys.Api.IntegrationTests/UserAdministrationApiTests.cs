using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Api.IntegrationTests;

[Collection(PostgreSqlGroup.Name)]
public sealed class UserAdministrationApiTests(PostgreSql database)
{
    private const string Temporary = "senha-provisoria-1";
    private const string Chosen = "senha-escolhida-22";

    private static readonly string[] Operator = ["registry.companies.view"];

    private static readonly string[] Admin =
    [
        "identity.users.view", "identity.users.create", "identity.users.edit", "identity.users.deactivate",
        "identity.roles.view", "identity.roles.manage", "registry.companies.view"
    ];

    private static readonly string[] PayrollEdit = ["payroll.runs.edit"];

    private static readonly string[] InvisibleNames = ["Cai\u0000xa", "Cai\u200Bxa", "Cai\u00A0xa"];

    private static readonly object AllCompanies = new { all = true };

    [Fact]
    public async Task MasterCreatesARoleAndAUserWhoMustChangeTheTemporaryPassword()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();

        var role = await CreateRoleAsync(master, "Operador", Operator);
        var user = await CreateUserAsync(master, "Ana", role, AllCompanies);

        Assert.Equal("ana", user.GetProperty("userName").GetString());
        Assert.True(user.GetProperty("mustChangePassword").GetBoolean());
        var browser = app.NewBrowser();
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.LoginAsync("ana", Temporary)).StatusCode);
        await ChangePasswordAsync(browser, "ana", Temporary, Chosen);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync("ana", Chosen)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.GetAsync("/roles")).StatusCode);

        var users = await Browser.JsonAsync(await master.GetAsync("/users"));
        Assert.Equal(2, users.GetProperty("total").GetInt32());
        var again = await master.PostAsync("/users", NewUser("ANA", role, AllCompanies));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var sameName = await master.PostAsync("/roles", new { name = "operador", permissions = Operator });
        Assert.Equal(HttpStatusCode.Conflict, sameName.StatusCode);
    }

    [Fact]
    public async Task NobodyGrantsWhatTheyDoNotHaveNorTouchesWhoHasMore()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var adminRole = await CreateRoleAsync(master, "Administrador", Admin);
        var strongRole = await CreateRoleAsync(master, "Folha", PayrollEdit);
        var operatorRole = await CreateRoleAsync(master, "Operador", Operator);
        var strong = await CreateUserAsync(master, "forte", strongRole, AllCompanies);
        var admin = await SignInNewUserAsync(app, master, "admin", adminRole, AllCompanies);
        var users = await Browser.JsonAsync(await master.GetAsync("/users?pageSize=100"));
        var masterUser = users.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("userName").GetString() == "master");
        var masterRole = masterUser.GetProperty("roleId").GetGuid();

        var newRole = await admin.PostAsync("/roles", new { name = "Escalada", permissions = PayrollEdit });
        var grant = await admin.PutAsync($"/roles/{operatorRole}", new
        {
            name = "Operador",
            permissions = PayrollEdit,
            version = await RoleVersionAsync(admin, operatorRole)
        });
        var strip = await admin.PutAsync($"/roles/{strongRole}", new
        {
            name = "Folha",
            permissions = Array.Empty<string>(),
            version = await RoleVersionAsync(admin, strongRole)
        });
        var assignStrong = await admin.PostAsync("/users", NewUser("novo", strongRole, AllCompanies));
        var assignMaster = await admin.PostAsync("/users", NewUser("novo", masterRole, AllCompanies));
        var takeOver = await admin.PostAsync($"/users/{Id(strong)}/reset-password", new { password = Temporary });
        var deactivateStrong = await admin.PostAsync($"/users/{Id(strong)}/deactivate");
        var resetMaster = await admin.PostAsync($"/users/{Id(masterUser)}/reset-password", new { password = Temporary });
        var editMaster = await admin.PutAsync($"/users/{Id(masterUser)}", Edit(masterUser, operatorRole, AllCompanies));

        foreach (var response in new[]
        {
            newRole, grant, strip, assignStrong, assignMaster, takeOver, deactivateStrong, resetMaster, editMaster
        })
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        await CreateUserAsync(admin, "permitido", operatorRole, AllCompanies);
    }

    [Fact]
    public async Task ACompanyScopedAdministratorStaysInsideTheirCompanies()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var first = await CreateCompanyAsync(master, "Primeira", "12ABC34501DE35");
        var second = await CreateCompanyAsync(master, "Segunda", "11222333000181");
        var adminRole = await CreateRoleAsync(master, "Administrador", Admin);
        var operatorRole = await CreateRoleAsync(master, "Operador", Operator);
        var outside = await CreateUserAsync(master, "fora", operatorRole, Only(second));
        await CreateUserAsync(master, "geral", operatorRole, AllCompanies);
        var admin = await SignInNewUserAsync(app, master, "admin", adminRole, Only(first));

        var list = await Browser.JsonAsync(await admin.GetAsync("/users"));
        Assert.Equal(["admin"], list.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("userName").GetString()));
        var all = await admin.PostAsync("/users", NewUser("um", operatorRole, AllCompanies));
        var other = await admin.PostAsync("/users", NewUser("dois", operatorRole, Only(second)));
        var hidden = await admin.PostAsync($"/users/{Id(outside)}/deactivate");
        var role = await admin.PostAsync("/roles", new { name = "Local", permissions = Operator });
        var unknown = await master.PostAsync("/users", NewUser("tres", operatorRole, Only(Guid.NewGuid())));

        Assert.Equal(HttpStatusCode.Forbidden, all.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, role.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        await CreateUserAsync(admin, "dentro", operatorRole, Only(first));
    }

    [Fact]
    public async Task TheRecoveryAccountAndTheMasterRoleCannotBeChanged()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var operatorRole = await CreateRoleAsync(master, "Operador", Operator);
        var users = await Browser.JsonAsync(await master.GetAsync("/users"));
        var self = users.GetProperty("items")[0];
        var masterRole = self.GetProperty("roleId").GetGuid();
        var other = await SignInNewUserAsync(app, master, "segundo", masterRole, AllCompanies);

        var deactivate = await other.PostAsync($"/users/{Id(self)}/deactivate");
        var demote = await other.PutAsync($"/users/{Id(self)}", Edit(self, operatorRole, AllCompanies));
        var reset = await other.PostAsync($"/users/{Id(self)}/reset-password", new { password = Temporary });
        var role = await master.PutAsync($"/roles/{masterRole}", new
        {
            name = "Outro",
            permissions = Operator,
            version = await RoleVersionAsync(master, masterRole)
        });

        Assert.Equal(HttpStatusCode.Conflict, deactivate.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, demote.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, role.StatusCode);
    }

    [Fact]
    public async Task DeactivationAndPasswordResetRevokeSessionsAndAreAudited()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var operatorRole = await CreateRoleAsync(master, "Operador", Operator);
        var browser = await SignInNewUserAsync(app, master, "ana", operatorRole, AllCompanies);
        var list = await Browser.JsonAsync(await master.GetAsync("/users"));
        var ana = list.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("userName").GetString() == "ana");

        var off = await master.PostAsync($"/users/{Id(ana)}/deactivate");
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/me")).StatusCode);
        var on = await master.PostAsync($"/users/{Id(ana)}/reactivate");
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        // Reativar não revive a sessão antiga.
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync("/auth/refresh")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.LoginAsync("ana", Chosen)).StatusCode);

        var reset = await master.PostAsync($"/users/{Id(ana)}/reset-password", new { password = Temporary });
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.LoginAsync("ana", Chosen)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await browser.LoginAsync("ana", Temporary)).StatusCode);

        var current = (await Browser.JsonAsync(await master.GetAsync("/users"))).GetProperty("items")
            .EnumerateArray().Single(item => item.GetProperty("userName").GetString() == "ana");
        var narrowed = await master.PostAsync("/roles", new { name = "Vazio", permissions = Array.Empty<string>() });
        var empty = Id(await Browser.JsonAsync(narrowed));
        var changed = await master.PutAsync($"/users/{Id(ana)}", Edit(current, empty, AllCompanies));
        var stale = await master.PutAsync($"/users/{Id(ana)}", Edit(current, operatorRole, AllCompanies));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        foreach (var type in new[]
        {
            "RoleCreated", "UserCreated", "UserDeactivated", "UserReactivated", "PasswordReset", "UserAccessChanged"
        })
        {
            Assert.True(await CountAsync(app, $"type = '{type}' AND actor_user_id IS NOT NULL") >= 1, type);
        }

        Assert.Equal(1, await CountAsync(
            app, "type = 'RoleCreated' AND role_id IS NOT NULL AND details LIKE '%registry.companies.view%'"));
    }

    [Theory]
    [InlineData("/users", true, HttpStatusCode.Unauthorized)]
    [InlineData("/users", false, HttpStatusCode.Forbidden)]
    [InlineData("/companies", true, HttpStatusCode.Unauthorized)]
    [InlineData("/companies/6f1b1d0e-0000-4000-8000-000000000001/employee-imports", true, HttpStatusCode.Unauthorized)]
    [InlineData("/payroll/runs/6f1b1d0e-0000-4000-8000-000000000001/previous-entries", true, HttpStatusCode.Unauthorized)]
    [InlineData("/employees/6f1b1d0e-0000-4000-8000-000000000001/termination", true, HttpStatusCode.Unauthorized)]
    public async Task AccessLostWhileTheBodyIsStillArrivingRefusesTheRequest(
        string path, bool deactivate, HttpStatusCode expected)
    {
        await using var app = await ApiApp.StartAsync(
            database, (ApiApp.LogAuthorization, "1"));
        var master = await app.SignedInAsync();
        var masterRole = (await Browser.JsonAsync(await master.GetAsync("/users")))
            .GetProperty("items")[0].GetProperty("roleId").GetGuid();
        var operatorRole = await CreateRoleAsync(master, "Operador", Operator);
        var second = await SignInNewUserAsync(app, master, "segundo", masterRole, AllCompanies);
        var secondUser = await FindUserAsync(master, "segundo");

        // Sem os tratadores de redirecionamento e cookie, que guardariam o corpo inteiro antes de enviar.
        using var client = app.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        using var request = new HttpRequestMessage(
            path.EndsWith("/termination", StringComparison.Ordinal) ? HttpMethod.Put : HttpMethod.Post, path);
        var body = new HeldContent(path.EndsWith("/employee-imports", StringComparison.Ordinal)
            ? "nome;cpf;admissao;salario;cargo\nIntruso;12345678909;05/03/2026;1000;Auxiliar\n"
            : JsonSerializer.Serialize(path == "/users"
                ? NewUser("intruso", deactivate ? masterRole : operatorRole, AllCompanies)
                : new { legalName = "Intrusa", cnpj = "12ABC34501DE35", terminationDate = "2026-03-31" }));
        request.Content = body;
        request.Headers.Add("X-SudoSys-Csrf", "1");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", second.AccessToken);
        var authorized = Authorizations(app);
        var sending = client.SendAsync(request);
        await UntilAsync(() => Task.FromResult(Authorizations(app) > authorized));

        using var lost = deactivate
            ? await master.PostAsync($"/users/{Id(secondUser)}/deactivate")
            : await master.PutAsync($"/users/{Id(secondUser)}", Edit(secondUser, operatorRole, AllCompanies));
        Assert.Equal(HttpStatusCode.OK, lost.StatusCode);
        body.Release();
        using var response = await sending;

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(2, (await Browser.JsonAsync(await master.GetAsync("/users"))).GetProperty("total").GetInt32());
        Assert.Equal(0, (await Browser.JsonAsync(await master.GetAsync("/companies"))).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task TheActorIsCheckedAgainInsideTheWrite()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var adminRole = await CreateRoleAsync(master, "Administrador", Admin);
        var operatorRole = await CreateRoleAsync(master, "Operador", Operator);
        await SignInNewUserAsync(app, master, "admin", adminRole, AllCompanies);
        var admin = await FindUserAsync(master, "admin");
        AccessContext stale;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var officeId = (await scope.ServiceProvider.GetRequiredService<IOfficeDirectory>()
                .FindOfficeIdAsync(default))!.Value;
            var session = await SessionOfAsync(app, Id(admin));
            stale = (await scope.ServiceProvider.GetRequiredService<AccessService>().ResolveAsync(
                officeId, UserId.From(Id(admin)).Value, SessionId.From(session).Value, default))!;
        }

        Assert.Equal(HttpStatusCode.OK, (await master.PostAsync($"/users/{Id(admin)}/deactivate")).StatusCode);
        await using var later = app.Services.CreateAsyncScope();
        var result = await later.ServiceProvider.GetRequiredService<UserAdministrationService>().CreateUserAsync(
            stale, "intruso", "Intruso", Temporary, operatorRole, CompanyScope.All(), default);

        Assert.Equal("auth.access_lost", result.Error.Code);
    }

    [Fact]
    public async Task ALoginBetweenReadingAndSavingDoesNotCauseAConflict()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var operatorRole = await CreateRoleAsync(master, "Operador", Operator);
        var other = await CreateRoleAsync(master, "Outro", Operator);
        var browser = await SignInNewUserAsync(app, master, "ana", operatorRole, AllCompanies);
        var read = await FindUserAsync(master, "ana");

        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.LoginAsync("ana", "senha-errada-000")).StatusCode);
        var edit = await master.PutAsync($"/users/{Id(read)}", Edit(read, other, AllCompanies));
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);

        // A linha muda enquanto a desativação está em curso, como num login simultâneo.
        await using var connection = new NpgsqlConnection(app.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var touch = new NpgsqlCommand(
            "UPDATE identity.users SET failed_login_count = failed_login_count WHERE user_name = 'ana'", connection))
        {
            await touch.ExecuteNonQueryAsync();
        }

        var deactivating = master.PostAsync($"/users/{Id(read)}/deactivate");
        await UntilAsync(async () => await ScalarAsync(
            app, "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'") > 0);

        await transaction.CommitAsync();
        using var deactivated = await deactivating;
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);
    }

    [Fact]
    public async Task RoleNamesStayUniqueAndVisible()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();

        var parallel = await Task.WhenAll(Enumerable.Range(0, 6).Select(index => master.PostAsync(
            "/roles", new { name = index % 2 == 0 ? "Caixa" : "CAIXA", permissions = Operator })));

        Assert.Equal(1, parallel.Count(response => response.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5, parallel.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        var direct = await Assert.ThrowsAsync<PostgresException>(() => PostgreSql.ExecuteAsync(
            app.ConnectionString,
            "INSERT INTO identity.roles (id, office_id, name, is_system, permissions) "
            + "SELECT gen_random_uuid(), office_id, 'caixa', false, permissions FROM identity.roles WHERE name ILIKE 'caixa'"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, direct.SqlState);
        foreach (var name in new[] { "Cai\u0000xa 2", "Cai\u200Bxa", "Cai\u00A0xa" })
        {
            var response = await master.PostAsync("/roles", new { name, permissions = Operator });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task EveryUserNameThatCanBeCreatedCanSignIn()
    {
        await using var app = await ApiApp.StartAsync(database);
        var master = await app.SignedInAsync();
        var operatorRole = await CreateRoleAsync(master, "Operador", Operator);

        await SignInNewUserAsync(app, master, "ana\U0001F600", operatorRole, AllCompanies);
    }

    // Com limite: se a condição nunca chegar, o teste falha em vez de travar.
    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        var limit = DateTime.UtcNow.AddSeconds(20);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, "A condição esperada não chegou.");
            await Task.Delay(20);
        }
    }

    private static int Authorizations(ApiApp app) =>
        app.Logs.Count(line => line.StartsWith("Authorization was successful", StringComparison.Ordinal));

    private static async Task<JsonElement> FindUserAsync(Browser browser, string userName) =>
        (await Browser.JsonAsync(await browser.GetAsync("/users?pageSize=100"))).GetProperty("items")
            .EnumerateArray().Single(item => item.GetProperty("userName").GetString() == userName);

    private static async Task<Guid> SessionOfAsync(ApiApp app, Guid userId)
    {
        await using var connection = new NpgsqlConnection(app.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"SELECT id FROM identity.sessions WHERE user_id = '{userId}' AND revoked_at IS NULL", connection);
        return (Guid)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<long> ScalarAsync(ApiApp app, string sql)
    {
        await using var connection = new NpgsqlConnection(app.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>Corpo cuja segunda metade só sai quando o teste libera.</summary>
    private sealed class HeldContent : HttpContent
    {
        private readonly byte[] _json;
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public HeldContent(string json)
        {
            _json = Encoding.UTF8.GetBytes(json);
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        public void Release() => _release.SetResult();

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(_json.AsMemory(0, _json.Length / 2));
            await stream.FlushAsync();
            await _release.Task;
            await stream.WriteAsync(_json.AsMemory(_json.Length / 2));
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private static async Task<long> CountAsync(ApiApp app, string where)
    {
        await using var connection = new NpgsqlConnection(app.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM identity.access_events WHERE {where}", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static object Only(Guid company) => new { all = false, companyIds = new[] { company } };

    private static object NewUser(string userName, Guid roleId, object scope) =>
        new { userName, displayName = "Pessoa " + userName, password = Temporary, roleId, companyScope = scope };

    private static object Edit(JsonElement user, Guid roleId, object scope) =>
        new { roleId, companyScope = scope, version = user.GetProperty("version").GetString() };

    private static async Task<Guid> CreateCompanyAsync(Browser browser, string name, string cnpj)
    {
        using var response = await browser.PostAsync("/companies", new { legalName = name, cnpj });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Id(await Browser.JsonAsync(response));
    }

    private static async Task<Guid> CreateRoleAsync(Browser browser, string name, string[] permissions)
    {
        using var response = await browser.PostAsync("/roles", new { name, permissions });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return Id(await Browser.JsonAsync(response));
    }

    private static async Task<string> RoleVersionAsync(Browser browser, Guid roleId)
    {
        var roles = await Browser.JsonAsync(await browser.GetAsync("/roles"));
        return roles.EnumerateArray().Single(role => Id(role) == roleId).GetProperty("version").GetString()!;
    }

    private static async Task<JsonElement> CreateUserAsync(Browser browser, string userName, Guid roleId, object scope)
    {
        using var response = await browser.PostAsync("/users", NewUser(userName, roleId, scope));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Browser.JsonAsync(response);
    }

    private static async Task ChangePasswordAsync(Browser browser, string userName, string current, string next)
    {
        using var response = await browser.PostAsync(
            "/auth/password", new { userName, currentPassword = current, newPassword = next });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<Browser> SignInNewUserAsync(
        ApiApp app, Browser creator, string userName, Guid roleId, object scope)
    {
        await CreateUserAsync(creator, userName, roleId, scope);
        var browser = app.NewBrowser();
        await ChangePasswordAsync(browser, userName, Temporary, Chosen);
        using var login = await browser.LoginAsync(userName, Chosen);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return browser;
    }
}
