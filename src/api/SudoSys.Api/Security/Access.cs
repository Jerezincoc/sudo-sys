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
                && http.FindAccess()?.Permissions.Contains(permission) == true))
            .AddEndpointFilter(async (context, next) =>
            {
                var http = context.HttpContext;
                return HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)
                    ? await next(context)
                    : await RefreshAsync(http, permission) ?? await next(context);
            });

    // O token foi conferido antes de o corpo chegar, e quem envia decide quanto ele demora: o acesso é
    // lido de novo com o corpo já recebido.
    private static async Task<IResult?> RefreshAsync(HttpContext http, Permission permission)
    {
        var seen = http.RequiredAccess();
        var current = await http.RequestServices.GetRequiredService<AccessService>().ResolveAsync(
            seen.OfficeId, seen.UserId, seen.SessionId, http.RequestAborted);
        if (current is null)
        {
            return Problems.Result(StatusCodes.Status401Unauthorized, "auth.access_lost");
        }

        http.SetAccess(current);
        return current.Permissions.Contains(permission)
            ? null
            : Problems.Result(StatusCodes.Status403Forbidden, "auth.access_lost");
    }
}

/// <summary>Escritório da requisição: só existe depois de token e sessão conferidos.</summary>
public sealed class HttpTenantContext(IHttpContextAccessor accessor) : ITenantContext
{
    public OfficeId? OfficeId => accessor.HttpContext?.FindAccess()?.OfficeId;
}
