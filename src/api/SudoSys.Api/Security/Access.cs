using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.Registry.Application;
using SudoSys.SharedKernel;

namespace SudoSys.Api.Security;

public static class Access
{
    private static readonly object Key = new();

    public static void SetAccess(this HttpContext http, AccessContext access) => http.Items[Key] = access;

    public static AccessContext? FindAccess(this HttpContext http) => http.Items[Key] as AccessContext;

    public static AccessContext RequiredAccess(this HttpContext http) =>
        http.FindAccess() ?? throw new InvalidOperationException("The request is not authenticated.");

    public static Guid UserId(this HttpContext http) => http.RequiredAccess().UserId.Value;

    public static CompanyAccess CompanyAccess(this HttpContext http)
    {
        var scope = http.RequiredAccess().CompanyScope;
        return scope.IncludesAll ? Registry.Application.CompanyAccess.All : new CompanyAccess(scope.CompanyIds);
    }

    /// <summary>Permissão lida do banco nesta requisição; sem ela, 403.</summary>
    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, Permission permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context => context.Resource is HttpContext http
                && http.FindAccess()?.Permissions.Contains(permission) == true));
}

/// <summary>Escritório da requisição: só existe depois de token e sessão conferidos.</summary>
public sealed class HttpTenantContext(IHttpContextAccessor accessor) : ITenantContext
{
    public OfficeId? OfficeId => accessor.HttpContext?.FindAccess()?.OfficeId;
}
