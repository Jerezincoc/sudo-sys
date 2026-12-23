using System.Net;

namespace SudoSys.Api.Security;

public static class Guards
{
    public const string CsrfHeader = "X-SudoSys-Csrf";

    public static bool IsLoopback(this ConnectionInfo connection) =>
        connection.RemoteIpAddress is { } address
        && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    public static bool IsLoopbackName(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));

    /// <summary>TLS obrigatório fora de localhost (OD-007), qualquer que seja o endereço configurado.</summary>
    public static IApplicationBuilder UseTlsOutsideLoopback(this IApplicationBuilder app) =>
        app.Use((http, next) => http.Request.IsHttps || http.Connection.IsLoopback()
            ? next(http)
            : Problems.Write(http, StatusCodes.Status403Forbidden, "transport.tls_required"));

    /// <summary>
    /// Toda requisição que muda algo exige um header próprio, que outro site não consegue enviar sem
    /// CORS, e, se houver <c>Origin</c>, que ela seja a própria API ou uma origem configurada.
    /// </summary>
    public static IApplicationBuilder UseCsrfProtection(this IApplicationBuilder app, IReadOnlyList<string> origins) =>
        app.Use((http, next) =>
        {
            var request = http.Request;
            if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)
                || HttpMethods.IsOptions(request.Method))
            {
                return next(http);
            }

            var origin = request.Headers.Origin.ToString();
            var allowed = request.Headers[CsrfHeader] == "1"
                && (origin.Length == 0
                    || origin.Equals($"{request.Scheme}://{request.Host.Value}", StringComparison.OrdinalIgnoreCase)
                    || origins.Contains(origin, StringComparer.OrdinalIgnoreCase));
            return allowed ? next(http) : Problems.Write(http, StatusCodes.Status403Forbidden, "csrf.rejected");
        });
}
