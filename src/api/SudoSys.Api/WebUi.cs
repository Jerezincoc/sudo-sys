using Microsoft.Net.Http.Headers;

namespace SudoSys.Api;

/// <summary>
/// Entrega a tela compilada (<c>wwwroot</c>) pela própria API. Sem o build (testes e desenvolvimento
/// com o Vite) nada é mapeado.
/// </summary>
public static class WebUi
{
    // Só recursos da própria origem: a tela não usa script, estilo ou fonte de fora, nem embutidos.
    private const string ContentSecurityPolicy =
        "default-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";

    public static void AddSecurityHeaders(IHeaderDictionary headers)
    {
        headers.ContentSecurityPolicy = ContentSecurityPolicy;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Permissions-Policy"] = "camera=(), geolocation=(), microphone=()";
    }

    /// <summary>Vem antes do roteamento: os arquivos da tela são públicos.</summary>
    public static void UseWebUiFiles(this WebApplication app)
    {
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            // Os nomes em /assets têm hash do conteúdo; o resto continua sem cache.
            OnPrepareResponse = file =>
            {
                if (file.Context.Request.Path.StartsWithSegments("/assets"))
                {
                    file.Context.Response.Headers[HeaderNames.CacheControl] = "public, max-age=31536000, immutable";
                }
            }
        });
    }

    /// <summary>
    /// Endereço desconhecido abre a tela, menos sob os prefixos da API, que respondem como antes.
    /// </summary>
    public static void MapWebUiFallback(this WebApplication app)
    {
        if (app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists)
        {
            app.MapFallbackToFile("{*path:regex(^(?!(auth|companies|employees|health|me|payroll|payslips|permissions|roles|setup|users)(/|$)).*$):nonfile}", "index.html")
                .AllowAnonymous();
        }
    }
}
