using System.Net;
using System.Text.Json;
using Npgsql;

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
