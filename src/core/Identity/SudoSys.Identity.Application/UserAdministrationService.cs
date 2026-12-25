using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Application;

public sealed record UserView(
    Guid Id,
    string UserName,
    string DisplayName,
    Guid RoleId,
    string RoleName,
    string Status,
    bool MustChangePassword,
    bool CompanyScopeAll,
    IReadOnlyList<Guid> CompanyIds,
    string Version,
    bool Manageable);

public sealed record RoleView(
    Guid Id,
    string Name,
    IReadOnlyList<string> Permissions,
    bool Master,
    bool Assignable,
    bool Editable,
    string Version);

public static class AdministrationErrors
{
    public static Error UserNotFound { get; } = new("user.not_found", "User not found.");

    public static Error RoleNotFound { get; } = new("role.not_found", "Role not found.");

    public static Error UserNameInUse { get; } = new("user.user_name.in_use", "User name already in use.");

    public static Error RoleNameInUse { get; } = new("role.name.in_use", "Role name already in use.");

    public static Error RoleBeyondAccess { get; } =
        new("role.beyond_your_access", "The role has permissions you do not have.");

    public static Error UserBeyondAccess { get; } =
        new("user.beyond_your_access", "The user has more access than you.");

    public static Error ScopeBeyondAccess { get; } =
        new("user.scope_beyond_your_access", "The company scope goes beyond yours.");

    public static Error RolesNeedFullScope { get; } =
        new("role.scope_forbidden", "Roles apply to every company: managing them requires access to all.");

    public static Error MasterRoleImmutable { get; } =
        new("role.master.immutable", "The MASTER role cannot be changed.");

    public static Error SystemRoleImmutable { get; } =
        new("role.system.immutable", "System roles cannot be changed.");

    public static Error RecoveryAccount { get; } =
        new("user.recovery_account_protected", "The installation MASTER cannot be deactivated or changed.");

    public static Error OwnAccount { get; } =
        new("user.self_operation", "This operation cannot be applied to your own account.");

    public static Error UserConflict { get; } =
        new("user.version_conflict", "The user was changed by another operation.");

    public static Error RoleConflict { get; } =
        new("role.version_conflict", "The role was changed by another operation.");

    public static Error AccessLost { get; } =
        new("auth.access_lost", "Your access changed; nothing was saved.");
}

/// <summary>
/// Usuários e perfis do escritório. Ninguém concede o que não tem, nem altera quem tem mais acesso; cada
/// gravação leva junto o evento de auditoria e, quando tira o acesso, a revogação das sessões.
/// </summary>
public sealed class UserAdministrationService(
    IAuthenticationStoreFactory stores,
    IPasswordHasher hasher,
    TimeProvider time,
    AuthenticationOptions options)
{
    public async Task<IReadOnlyList<UserView>> ListUsersAsync(
        AccessContext actor, CancellationToken cancellationToken)
    {
        await using var scope = await OpenAsync(actor, cancellationToken);
        var roles = (await scope.Store.ListRolesAsync(cancellationToken)).ToDictionary(role => role.Id);
        var users = await scope.Store.ListUsersAsync(cancellationToken);
        return [.. users
            .Where(user => actor.CompanyScope.Covers(user.CompanyScope))
            .Select(user => scope.View(user, roles[user.RoleId]))];
    }

    public async Task<IReadOnlyList<RoleView>> ListRolesAsync(
        AccessContext actor, CancellationToken cancellationToken)
    {
        await using var scope = await OpenAsync(actor, cancellationToken);
        var roles = await scope.Store.ListRolesAsync(cancellationToken);
        return [.. roles.Select(scope.View)];
    }

    public async Task<Result<UserView>> CreateUserAsync(
        AccessContext actor,
        string userName,
        string displayName,
        string password,
        Guid roleId,
        CompanyScope companyScope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(companyScope);
        if (PasswordRules.Check(password, options) is { } invalid)
        {
            return Result.Failure<UserView>(invalid);
        }

        await using var scope = await OpenForWriteAsync(actor, PermissionCatalog.IdentityUsersCreate, cancellationToken);
        if (scope is null)
        {
            return Result.Failure<UserView>(AdministrationErrors.AccessLost);
        }

        actor = scope.Actor;
        var role = await FindRoleAsync(scope.Store, roleId, cancellationToken);
        if (role is null)
        {
            return Result.Failure<UserView>(AdministrationErrors.RoleNotFound);
        }

        if (scope.CheckGrant(role, companyScope) is { } refused)
        {
            return Result.Failure<UserView>(refused);
        }

        var created = User.Create(actor.OfficeId, userName, displayName, role, companyScope);
        if (created.IsFailure)
        {
            return Result.Failure<UserView>(created.Error);
        }

        var user = created.Value;
        var stored = user.SetInitialPassword(hasher.Hash(password));
        if (stored.IsFailure)
        {
            return Result.Failure<UserView>(stored.Error);
        }

        if (await scope.Store.FindUserByNameAsync(user.UserName, cancellationToken) is not null)
        {
            return Result.Failure<UserView>(AdministrationErrors.UserNameInUse);
        }

        scope.Store.Add(user);
        scope.Store.Add(Event(actor, AccessEventType.UserCreated, user.Id, details: Json(Access(user))));
        if (!await scope.Store.TrySaveNewUserAsync(cancellationToken))
        {
            return Result.Failure<UserView>(AdministrationErrors.UserNameInUse);
        }

        await scope.Store.CommitAsync(cancellationToken);
        return Result.Success(scope.View(user, role));
    }

    public Task<Result<UserView>> ChangeAccessAsync(
        AccessContext actor,
        Guid userId,
        Guid roleId,
        CompanyScope companyScope,
        string? version,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(companyScope);
        return ManageAsync(actor, userId, PermissionCatalog.IdentityUsersEdit, async (scope, user, _) =>
        {
            if (AccessVersion(user) != version)
            {
                return Result.Failure<UserView>(AdministrationErrors.UserConflict);
            }

            var role = await FindRoleAsync(scope.Store, roleId, cancellationToken);
            if (role is null)
            {
                return Result.Failure<UserView>(AdministrationErrors.RoleNotFound);
            }

            if (scope.CheckGrant(role, companyScope) is { } refused)
            {
                return Result.Failure<UserView>(refused);
            }

            actor = scope.Actor;
            var before = Access(user);
            var changed = user.AssignRole(role);
            changed = changed.IsFailure ? changed : user.ChangeScope(companyScope);
            if (changed.IsFailure)
            {
                return Result.Failure<UserView>(changed.Error);
            }

            scope.Store.Add(Event(
                actor, AccessEventType.UserAccessChanged, user.Id,
                details: Json(new { before, after = Access(user) })));
            await scope.Store.SaveChangesAsync(cancellationToken);
            await scope.Store.CommitAsync(cancellationToken);
            return Result.Success(scope.View(user, role));
        }, cancellationToken);
    }

    public Task<Result<UserView>> DeactivateAsync(
        AccessContext actor, Guid userId, CancellationToken cancellationToken) =>
        ChangeSessionsAsync(
            actor, userId, PermissionCatalog.IdentityUsersDeactivate, user => user.Deactivate(),
            AccessEventType.UserDeactivated,
            SessionRevocationReason.UserDeactivated, cancellationToken);

    // Também revoga: nenhuma sessão de antes pode reviver com o usuário.
    public Task<Result<UserView>> ReactivateAsync(
        AccessContext actor, Guid userId, CancellationToken cancellationToken) =>
        ChangeSessionsAsync(
            actor, userId, PermissionCatalog.IdentityUsersDeactivate, user => user.Reactivate(),
            AccessEventType.UserReactivated,
            SessionRevocationReason.UserReactivated, cancellationToken);

    public async Task<Result<UserView>> ResetPasswordAsync(
        AccessContext actor, Guid userId, string password, CancellationToken cancellationToken)
    {
        if (PasswordRules.Check(password, options) is { } invalid)
        {
            return Result.Failure<UserView>(invalid);
        }

        var hash = hasher.Hash(password);
        return await ChangeSessionsAsync(
            actor, userId, PermissionCatalog.IdentityUsersEdit, user => user.ResetPassword(hash),
            AccessEventType.PasswordReset,
            SessionRevocationReason.PasswordReset, cancellationToken);
    }

    public async Task<Result<RoleView>> CreateRoleAsync(
        AccessContext actor, string name, IReadOnlyList<string> permissions, CancellationToken cancellationToken)
    {
        await using var scope = await OpenForWriteAsync(actor, PermissionCatalog.IdentityRolesManage, cancellationToken);
        if (scope is null)
        {
            return Result.Failure<RoleView>(AdministrationErrors.AccessLost);
        }

        actor = scope.Actor;
        if (!actor.CompanyScope.IncludesAll)
        {
            return Result.Failure<RoleView>(AdministrationErrors.RolesNeedFullScope);
        }

        var parsed = Parse(actor, permissions);
        if (parsed.IsFailure)
        {
            return Result.Failure<RoleView>(parsed.Error);
        }

        var created = Role.CreateCustom(actor.OfficeId, name, parsed.Value);
        if (created.IsFailure)
        {
            return Result.Failure<RoleView>(created.Error);
        }

        var role = created.Value;
        if (await NameTakenAsync(scope.Store, role, cancellationToken))
        {
            return Result.Failure<RoleView>(AdministrationErrors.RoleNameInUse);
        }

        scope.Store.Add(role);
        scope.Store.Add(Event(actor, AccessEventType.RoleCreated, roleId: role.Id, details: Json(Describe(role))));
        if (!await scope.Store.TrySaveRoleAsync(cancellationToken))
        {
            return Result.Failure<RoleView>(AdministrationErrors.RoleNameInUse);
        }

        await scope.Store.CommitAsync(cancellationToken);
        return Result.Success(scope.View(role));
    }

    public async Task<Result<RoleView>> EditRoleAsync(
        AccessContext actor,
        Guid roleId,
        string name,
        IReadOnlyList<string> permissions,
        string? version,
        CancellationToken cancellationToken)
    {
        await using var scope = await OpenForWriteAsync(actor, PermissionCatalog.IdentityRolesManage, cancellationToken);
        if (scope is null)
        {
            return Result.Failure<RoleView>(AdministrationErrors.AccessLost);
        }

        actor = scope.Actor;
        var role = await FindRoleAsync(scope.Store, roleId, cancellationToken);
        if (role is null)
        {
            return Result.Failure<RoleView>(AdministrationErrors.RoleNotFound);
        }

        var refused = role.IsSystem ? AdministrationErrors.SystemRoleImmutable
            : role.Id == scope.Office.MasterRoleId ? AdministrationErrors.MasterRoleImmutable
            : !actor.CompanyScope.IncludesAll ? AdministrationErrors.RolesNeedFullScope
            : !role.Permissions.All(actor.Permissions.Contains) ? AdministrationErrors.RoleBeyondAccess
            : scope.Store.VersionOf(role) != version ? AdministrationErrors.RoleConflict
            : null;
        if (refused is not null)
        {
            return Result.Failure<RoleView>(refused);
        }

        var parsed = Parse(actor, permissions);
        if (parsed.IsFailure)
        {
            return Result.Failure<RoleView>(parsed.Error);
        }

        var before = Describe(role);
        var renamed = role.Rename(name);
        if (renamed.IsFailure)
        {
            return Result.Failure<RoleView>(renamed.Error);
        }

        if (await NameTakenAsync(scope.Store, role, cancellationToken))
        {
            return Result.Failure<RoleView>(AdministrationErrors.RoleNameInUse);
        }

        foreach (var permission in role.Permissions.Except(parsed.Value).ToList())
        {
            _ = role.Revoke(permission);
        }

        foreach (var permission in parsed.Value)
        {
            _ = role.Grant(permission);
        }

        scope.Store.Add(Event(
            actor, AccessEventType.RoleChanged, roleId: role.Id,
            details: Json(new { before, after = Describe(role) })));
        try
        {
            if (!await scope.Store.TrySaveRoleAsync(cancellationToken))
            {
                return Result.Failure<RoleView>(AdministrationErrors.RoleNameInUse);
            }
        }
        catch (ConcurrencyConflictException)
        {
            return Result.Failure<RoleView>(AdministrationErrors.RoleConflict);
        }

        await scope.Store.CommitAsync(cancellationToken);
        return Result.Success(scope.View(role));
    }

    private Task<Result<UserView>> ChangeSessionsAsync(
        AccessContext actor,
        Guid userId,
        Permission required,
        Func<User, Result> change,
        AccessEventType type,
        SessionRevocationReason reason,
        CancellationToken cancellationToken) =>
        ManageAsync(actor, userId, required, async (scope, user, role) =>
        {
            var changed = change(user);
            if (changed.IsFailure)
            {
                return Result.Failure<UserView>(changed.Error);
            }

            scope.Store.Add(Event(scope.Actor, type, user.Id));
            await scope.Store.SaveRevokingSessionsAsync(user.Id, reason, time.GetUtcNow(), cancellationToken);
            await scope.Store.CommitAsync(cancellationToken);
            return Result.Success(scope.View(user, role));
        }, cancellationToken);

    // As regras comuns a toda alteração de um usuário existente.
    private async Task<Result<UserView>> ManageAsync(
        AccessContext actor,
        Guid userId,
        Permission required,
        Func<Administration, User, Role, Task<Result<UserView>>> operation,
        CancellationToken cancellationToken)
    {
        await using var scope = await OpenForWriteAsync(actor, required, cancellationToken);
        if (scope is null)
        {
            return Result.Failure<UserView>(AdministrationErrors.AccessLost);
        }

        actor = scope.Actor;
        var id = UserId.From(userId);
        User? user = null;
        if (id.IsSuccess)
        {
            await scope.Store.LockUserAsync(id.Value, cancellationToken);
            user = await scope.Store.FindUserAsync(id.Value, cancellationToken);
        }
        // Quem está fora do escopo de quem pede não existe para ele.
        if (user is null || !actor.CompanyScope.Covers(user.CompanyScope))
        {
            return Result.Failure<UserView>(AdministrationErrors.UserNotFound);
        }

        if (user.Id == actor.UserId)
        {
            return Result.Failure<UserView>(AdministrationErrors.OwnAccount);
        }

        var role = (await scope.Store.FindRoleAsync(user.RoleId, cancellationToken))!;
        if (!scope.Reaches(role))
        {
            return Result.Failure<UserView>(AdministrationErrors.UserBeyondAccess);
        }

        // Conta do código de recuperação: mantê-la ativa e MASTER garante que sempre reste um MASTER.
        if (user.Id == scope.Office.MasterUserId)
        {
            return Result.Failure<UserView>(AdministrationErrors.RecoveryAccount);
        }

        try
        {
            return await operation(scope, user, role);
        }
        catch (ConcurrencyConflictException)
        {
            return Result.Failure<UserView>(AdministrationErrors.UserConflict);
        }
    }

    private static async Task<Role?> FindRoleAsync(
        IAuthenticationStore store, Guid roleId, CancellationToken cancellationToken)
    {
        var id = RoleId.From(roleId);
        return id.IsSuccess ? await store.FindRoleAsync(id.Value, cancellationToken) : null;
    }

    private async Task<Administration> OpenAsync(AccessContext actor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var store = stores.Open(actor.OfficeId);
        var office = (await store.FindOfficeAsync(cancellationToken))!;
        var self = (await store.FindUserAsync(actor.UserId, cancellationToken))!;
        return new Administration(store, office, actor, self.RoleId);
    }

    /// <summary>
    /// Na transação da gravação, relê quem pede: o acesso recebido pode já não valer. Nulo recusa.
    /// </summary>
    private async Task<Administration?> OpenForWriteAsync(
        AccessContext actor, Permission required, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var store = stores.Open(actor.OfficeId);
        await store.BeginAdministrationAsync(cancellationToken);
        var session = await store.FindSessionAsync(actor.SessionId, cancellationToken);
        var self = await store.FindUserAsync(actor.UserId, cancellationToken);
        var office = await store.FindOfficeAsync(cancellationToken);
        var role = self is null ? null : await store.FindRoleAsync(self.RoleId, cancellationToken);
        if (session is null || session.UserId != actor.UserId || !session.IsActive(time.GetUtcNow())
            || self is null || self.Status == UserStatus.Deactivated || self.MustChangePassword
            || office is null || role is null || !office.PermissionsOf(role).Contains(required))
        {
            await store.DisposeAsync();
            return null;
        }

        var current = actor with { Permissions = office.PermissionsOf(role), CompanyScope = self.CompanyScope };
        return new Administration(store, office, current, self.RoleId);
    }

    private static Result<IReadOnlyList<Permission>> Parse(AccessContext actor, IReadOnlyList<string> values)
    {
        var permissions = new List<Permission>();
        foreach (var value in values)
        {
            var permission = Permission.Create(value);
            if (permission.IsFailure || !PermissionCatalog.Contains(permission.Value))
            {
                return Result.Failure<IReadOnlyList<Permission>>(
                    new Error("role.permission.unknown", "Permission is outside the catalog."));
            }

            if (!actor.Permissions.Contains(permission.Value))
            {
                return Result.Failure<IReadOnlyList<Permission>>(AdministrationErrors.RoleBeyondAccess);
            }

            permissions.Add(permission.Value);
        }

        return Result.Success<IReadOnlyList<Permission>>(permissions);
    }

    private static async Task<bool> NameTakenAsync(
        IAuthenticationStore store, Role role, CancellationToken cancellationToken) =>
        (await store.ListRolesAsync(cancellationToken)).Any(other =>
            other.Id != role.Id && string.Equals(other.Name, role.Name, StringComparison.OrdinalIgnoreCase));

    private AccessEvent Event(
        AccessContext actor,
        AccessEventType type,
        UserId? userId = null,
        RoleId? roleId = null,
        string? details = null) =>
        AccessEvent.Record(
            actor.OfficeId, time.GetUtcNow(), type, Guid.CreateVersion7(), userId, actor.UserId,
            actor.SessionId, roleId, details);

    // Só o que a edição grava: o xmin mudaria a cada login, até nos recusados.
    private static string AccessVersion(User user) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{user.RoleId.Value:N}|{user.CompanyScope.IncludesAll}|"
        + string.Join(',', user.CompanyScope.CompanyIds.Select(id => id.Value).Order()))), 0, 8);

    private static object Access(User user) => new
    {
        roleId = user.RoleId.Value,
        allCompanies = user.CompanyScope.IncludesAll,
        companyIds = user.CompanyScope.CompanyIds.Select(id => id.Value).Order()
    };

    private static object Describe(Role role) => new
    {
        name = role.Name,
        permissions = role.Permissions.Select(permission => permission.Value).Order(StringComparer.Ordinal)
    };

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private sealed class Administration(
        IAuthenticationStore store, Office office, AccessContext actor, RoleId actorRole) : IAsyncDisposable
    {
        public IAuthenticationStore Store { get; } = store;

        public Office Office { get; } = office;

        public AccessContext Actor { get; } = actor;

        /// <summary>
        /// O perfil MASTER ganha toda permissão nova: ter hoje o mesmo conjunto não basta para lidar com ele.
        /// </summary>
        public bool Reaches(Role role) => role.Id == Office.MasterRoleId
            ? actorRole == Office.MasterRoleId
            : role.Permissions.All(Actor.Permissions.Contains);

        public Error? CheckGrant(Role role, CompanyScope scope) =>
            !Reaches(role) ? AdministrationErrors.RoleBeyondAccess
            : !Actor.CompanyScope.Covers(scope) ? AdministrationErrors.ScopeBeyondAccess
            : null;

        public UserView View(User user, Role role) => new(
            user.Id.Value,
            user.UserName,
            user.DisplayName,
            role.Id.Value,
            role.Name,
            user.Status.ToString().ToLowerInvariant(),
            user.MustChangePassword,
            user.CompanyScope.IncludesAll,
            [.. user.CompanyScope.CompanyIds.Select(id => id.Value).Order()],
            AccessVersion(user),
            user.Id != Actor.UserId && user.Id != Office.MasterUserId
                && Actor.CompanyScope.Covers(user.CompanyScope) && Reaches(role));

        public RoleView View(Role role) => new(
            role.Id.Value,
            role.Name,
            [.. Office.PermissionsOf(role).Select(permission => permission.Value).Order(StringComparer.Ordinal)],
            role.Id == Office.MasterRoleId,
            Reaches(role),
            !role.IsSystem && role.Id != Office.MasterRoleId && Actor.CompanyScope.IncludesAll && Reaches(role),
            Store.VersionOf(role));

        public ValueTask DisposeAsync() => Store.DisposeAsync();
    }
}
