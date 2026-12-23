using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace SudoSys.Api.Security;

/// <summary>Limites por origem e rota. PROVISÓRIOS (PROP-005).</summary>
public static class RateLimits
{
    /// <summary>Rotas que conferem senha.</summary>
    public const string Credentials = "credentials";

    /// <summary>Refresh e logout.</summary>
    public const string Session = "session";

    public static IServiceCollection AddSudoRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        var credentials = configuration.GetValue("SudoSys:RateLimit:CredentialsPerMinute", 10);
        var session = configuration.GetValue("SudoSys:RateLimit:SessionPerMinute", 60);
        return services.AddRateLimiter(options =>
        {
            options.OnRejected = (context, _) =>
                new ValueTask(Problems.Write(context.HttpContext, StatusCodes.Status429TooManyRequests, "rate_limited"));
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(Credentials, http => PerOrigin(http, credentials));
            options.AddPolicy(Session, http => PerOrigin(http, session));
        });
    }

    private static RateLimitPartition<string> PerOrigin(HttpContext http, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(
            $"{http.Connection.RemoteIpAddress}|{(http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText}",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1) });
}
