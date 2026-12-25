using SudoSys.Api.Security;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.Registry.Application;
using SudoSys.SharedKernel;

namespace SudoSys.Api.Endpoints;

public sealed class CompanyScopeRequest
{
    public bool All { get; init; }

    public IReadOnlyList<Guid>? CompanyIds { get; init; }
}

// Classes e não records: ToString nunca mostra senha.
public sealed class NewUserRequest
{
    public string? UserName { get; init; }

    public string? DisplayName { get; init; }

    public string? Password { get; init; }

    public Guid RoleId { get; init; }

    public CompanyScopeRequest? CompanyScope { get; init; }
}

public sealed class UserAccessRequest
{
    public Guid RoleId { get; init; }

    public CompanyScopeRequest? CompanyScope { get; init; }

    public string? Version { get; init; }
}

public sealed class ResetPasswordRequest
{
    public string? Password { get; init; }
}

public sealed class RoleRequest
{
    public string? Name { get; init; }

    public IReadOnlyList<string>? Permissions { get; init; }

    /// <summary>Só na edição: a versão lida.</summary>
    public string? Version { get; init; }
}

public static class UserAdministrationEndpoints
{
    private static readonly Error UnknownCompany =
        new("user.company_scope.unknown_company", "The company scope contains an unknown company.");

    public static void MapUserAdministration(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/users", async (
                UserAdministrationService users, HttpContext http, CancellationToken cancellationToken,
                int page = 1, int pageSize = 50) =>
            {
                if (page < 1 || pageSize is < 1 or > 100)
                {
                    return Problems.Result(StatusCodes.Status400BadRequest, "user.page.invalid");
                }

                var all = await users.ListUsersAsync(http.RequiredAccess(), cancellationToken);
                var items = all.Skip((int)Math.Min((long)(page - 1) * pageSize, all.Count)).Take(pageSize);
                return Results.Ok(new { items, total = all.Count, page, pageSize });
            })
            .RequirePermission(PermissionCatalog.IdentityUsersView);

        routes.MapPost("/users", async (
                NewUserRequest request, UserAdministrationService users, RegistryService registry,
                HttpContext http, CancellationToken cancellationToken) =>
            {
                var scope = await ScopeAsync(request.CompanyScope, registry, http, cancellationToken);
                if (scope.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status400BadRequest, scope.Error);
                }

                var result = await users.CreateUserAsync(
                    http.RequiredAccess(), request.UserName ?? string.Empty, request.DisplayName ?? string.Empty,
                    request.Password ?? string.Empty, request.RoleId, scope.Value, cancellationToken);
                return Respond(result, view => Results.Json(view, statusCode: StatusCodes.Status201Created));
            })
            .RequirePermission(PermissionCatalog.IdentityUsersCreate);

        routes.MapPut("/users/{id:guid}", async (
                Guid id, UserAccessRequest request, UserAdministrationService users, RegistryService registry,
                HttpContext http, CancellationToken cancellationToken) =>
            {
                var scope = await ScopeAsync(request.CompanyScope, registry, http, cancellationToken);
                if (scope.IsFailure)
                {
                    return Problems.Result(StatusCodes.Status400BadRequest, scope.Error);
                }

                return Respond(
                    await users.ChangeAccessAsync(
                        http.RequiredAccess(), id, request.RoleId, scope.Value, request.Version, cancellationToken),
                    Results.Ok);
            })
            .RequirePermission(PermissionCatalog.IdentityUsersEdit);

        routes.MapPost("/users/{id:guid}/reset-password", async (
                Guid id, ResetPasswordRequest request, UserAdministrationService users, HttpContext http,
                CancellationToken cancellationToken) =>
            Respond(
                await users.ResetPasswordAsync(
                    http.RequiredAccess(), id, request.Password ?? string.Empty, cancellationToken),
                Results.Ok))
            .RequirePermission(PermissionCatalog.IdentityUsersEdit);

        routes.MapPost("/users/{id:guid}/deactivate", async (
                Guid id, UserAdministrationService users, HttpContext http, CancellationToken cancellationToken) =>
            Respond(await users.DeactivateAsync(http.RequiredAccess(), id, cancellationToken), Results.Ok))
            .RequirePermission(PermissionCatalog.IdentityUsersDeactivate);

        routes.MapPost("/users/{id:guid}/reactivate", async (
                Guid id, UserAdministrationService users, HttpContext http, CancellationToken cancellationToken) =>
            Respond(await users.ReactivateAsync(http.RequiredAccess(), id, cancellationToken), Results.Ok))
            .RequirePermission(PermissionCatalog.IdentityUsersDeactivate);

        routes.MapGet("/roles", async (
                UserAdministrationService users, HttpContext http, CancellationToken cancellationToken) =>
            Results.Ok(await users.ListRolesAsync(http.RequiredAccess(), cancellationToken)))
            .RequirePermission(PermissionCatalog.IdentityRolesView);

        routes.MapGet("/permissions", () => Results.Ok(
                PermissionCatalog.All.Select(permission => permission.Value).Order(StringComparer.Ordinal)))
            .RequirePermission(PermissionCatalog.IdentityRolesView);

        routes.MapPost("/roles", async (
                RoleRequest request, UserAdministrationService users, HttpContext http,
                CancellationToken cancellationToken) =>
            Respond(
                await users.CreateRoleAsync(
                    http.RequiredAccess(), request.Name ?? string.Empty, request.Permissions ?? [],
                    cancellationToken),
                view => Results.Json(view, statusCode: StatusCodes.Status201Created)))
            .RequirePermission(PermissionCatalog.IdentityRolesManage);

        routes.MapPut("/roles/{id:guid}", async (
                Guid id, RoleRequest request, UserAdministrationService users, HttpContext http,
                CancellationToken cancellationToken) =>
            {
                // Sem a lista, a edição apagaria todas as permissões.
                if (request.Permissions is null)
                {
                    return Problems.Result(StatusCodes.Status400BadRequest, "role.permissions.required");
                }

                return Respond(
                    await users.EditRoleAsync(
                        http.RequiredAccess(), id, request.Name ?? string.Empty, request.Permissions,
                        request.Version, cancellationToken),
                    Results.Ok);
            })
            .RequirePermission(PermissionCatalog.IdentityRolesManage);
    }

    // A Identidade não lê o Cadastro (OD-013): aqui se confere que cada empresa existe e está no alcance.
    private static async Task<Result<CompanyScope>> ScopeAsync(
        CompanyScopeRequest? request, RegistryService registry, HttpContext http, CancellationToken cancellationToken)
    {
        if (request is { All: true })
        {
            return Result.Success(CompanyScope.All());
        }

        var ids = request?.CompanyIds ?? [];
        if (ids.Contains(Guid.Empty))
        {
            return Result.Failure<CompanyScope>(UnknownCompany);
        }

        var scope = CompanyScope.Specific(ids.Select(id => CompanyId.From(id).Value));
        if (scope.IsFailure)
        {
            return scope;
        }

        foreach (var id in ids)
        {
            if ((await registry.GetCompanyAsync(http.CompanyAccess(), id, cancellationToken)).IsFailure)
            {
                return Result.Failure<CompanyScope>(UnknownCompany);
            }
        }

        return scope;
    }

    private static IResult Respond<T>(Result<T> result, Func<T, IResult> success)
    {
        if (result.IsSuccess)
        {
            return success(result.Value);
        }

        var error = result.Error;
        if (error == AdministrationErrors.AccessLost)
        {
            return Problems.Result(StatusCodes.Status403Forbidden, error);
        }

        var status = error == AdministrationErrors.UserNotFound || error == AdministrationErrors.RoleNotFound
            ? StatusCodes.Status404NotFound
            : error == AdministrationErrors.RoleBeyondAccess || error == AdministrationErrors.UserBeyondAccess
                || error == AdministrationErrors.ScopeBeyondAccess || error == AdministrationErrors.RolesNeedFullScope
                ? StatusCodes.Status403Forbidden
                : error == AdministrationErrors.UserNameInUse || error == AdministrationErrors.RoleNameInUse
                    || error == AdministrationErrors.MasterRoleImmutable
                    || error == AdministrationErrors.SystemRoleImmutable
                    || error == AdministrationErrors.RecoveryAccount || error == AdministrationErrors.OwnAccount
                    || error == AdministrationErrors.UserConflict || error == AdministrationErrors.RoleConflict
                    || error.Code is "user.deactivated" or "user.not_deactivated"
                        ? StatusCodes.Status409Conflict
                        : StatusCodes.Status400BadRequest;
        return Problems.Result(status, error);
    }
}
