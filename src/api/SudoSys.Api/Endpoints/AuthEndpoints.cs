using System.Text;
using SudoSys.Api.Security;
using SudoSys.Identity.Application;

namespace SudoSys.Api.Endpoints;

// Classes e não records: ToString nunca mostra senha.
public sealed class SetupRequest
{
    public string? UserName { get; init; }

    public string? DisplayName { get; init; }

    public string? Password { get; init; }

    public string? SetupCode { get; init; }
}

public sealed class LoginRequest
{
    public string? UserName { get; init; }

    public string? Password { get; init; }
}

public sealed class PasswordRequest
{
    public string? UserName { get; init; }

    public string? CurrentPassword { get; init; }

    public string? NewPassword { get; init; }
}

public static class AuthEndpoints
{
    public const string RefreshCookie = "sudosys_refresh";

    public static void MapSetup(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/setup/status", async (SetupService setup, CancellationToken cancellationToken) =>
            Results.Ok(new { setupRequired = !await setup.IsSetUpAsync(cancellationToken) }))
            .AllowAnonymous();

        routes.MapPost("/setup", SetUpAsync).AllowAnonymous().RequireRateLimiting(RateLimits.Credentials);
    }

    public static void MapAuth(this IEndpointRouteBuilder routes)
    {
        var auth = routes.MapGroup("/auth").AllowAnonymous();
        auth.MapPost("/login", LoginAsync).RequireRateLimiting(RateLimits.Credentials);
        auth.MapPost("/refresh", RefreshAsync).RequireRateLimiting(RateLimits.Session);
        auth.MapPost("/logout", LogoutAsync).RequireRateLimiting(RateLimits.Session);
        auth.MapPost("/password", ChangePasswordAsync).RequireRateLimiting(RateLimits.Credentials);

        routes.MapGet("/me", (HttpContext http) =>
        {
            var access = http.RequiredAccess();
            return Results.Ok(new
            {
                userId = access.UserId.Value,
                userName = access.UserName,
                displayName = access.DisplayName,
                officeId = access.OfficeId.Value,
                permissions = access.Permissions.Select(permission => permission.Value).Order(StringComparer.Ordinal),
                companyScope = new
                {
                    all = access.CompanyScope.IncludesAll,
                    companyIds = access.CompanyScope.CompanyIds.Select(id => id.Value).Order()
                }
            });
        });
    }

    private static async Task<IResult> SetUpAsync(
        SetupRequest request,
        SetupService setup,
        SetupCode setupCode,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        // Um proxy na mesma máquina faria um pedido de fora parecer local: com cabeçalho de repasse, recusa.
        if (!http.Connection.IsLoopback() || !Guards.IsLoopbackName(http.Request.Host.Host)
            || http.Request.Headers.ContainsKey("X-Forwarded-For") || http.Request.Headers.ContainsKey("Forwarded"))
        {
            return Problems.Result(StatusCodes.Status403Forbidden, "setup.loopback_only");
        }

        if (await setup.IsSetUpAsync(cancellationToken))
        {
            return Problems.Result(StatusCodes.Status409Conflict, "setup.already_done");
        }

        if (!setupCode.Matches(request.SetupCode))
        {
            return Problems.Result(StatusCodes.Status403Forbidden, "setup.invalid_code");
        }

        var result = await setup.SetUpAsync(
            request.UserName ?? string.Empty,
            request.DisplayName ?? string.Empty,
            request.Password ?? string.Empty,
            Guid.CreateVersion7(),
            cancellationToken);
        if (result.IsFailure)
        {
            var status = result.Error.Code == "setup.already_done"
                ? StatusCodes.Status409Conflict
                : StatusCodes.Status400BadRequest;
            return Problems.Result(status, result.Error);
        }

        setupCode.Consume();
        return Results.Json(
            new { userName = request.UserName!.ToLowerInvariant(), recoveryCode = result.Value.RecoveryCode },
            statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        AccessService access,
        AuthenticationService authentication,
        AuthenticationOptions options,
        AccessTokens tokens,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var denied = InvalidCredentials();
        if (!IsPlausibleLogin(request.UserName) || !IsPlausiblePassword(request.Password, options)
            || await access.FindLoginAsync(request.UserName!, cancellationToken) is not { } login)
        {
            return denied;
        }

        var result = await authentication.LoginAsync(
            login.Office, login.User, request.Password!, Guid.CreateVersion7(), cancellationToken);
        if (result.IsFailure)
        {
            return denied;
        }

        if (result.Value.Tokens is not { } session)
        {
            return Problems.Result(StatusCodes.Status403Forbidden, "auth.password_change_required");
        }

        return SignedIn(http, tokens, options, login.Office, session);
    }

    private static async Task<IResult> RefreshAsync(
        AuthenticationService authentication,
        IOfficeDirectory offices,
        AuthenticationOptions options,
        AccessTokens tokens,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var token = http.Request.Cookies[RefreshCookie];
        if (token is not null)
        {
            var result = await authentication.RefreshAsync(token, Guid.CreateVersion7(), cancellationToken);
            // O refresh só tem êxito no escritório onde a sessão existe, que é o único.
            if (result.IsSuccess && await offices.FindOfficeIdAsync(cancellationToken) is { } officeId)
            {
                return SignedIn(http, tokens, options, officeId, result.Value);
            }

            http.Response.Cookies.Delete(RefreshCookie, Cookie(http));
        }

        return Problems.Result(StatusCodes.Status401Unauthorized, "auth.invalid_refresh_token");
    }

    private static async Task<IResult> LogoutAsync(
        AuthenticationService authentication, HttpContext http, CancellationToken cancellationToken)
    {
        if (http.Request.Cookies[RefreshCookie] is { } token)
        {
            await authentication.LogoutAsync(token, Guid.CreateVersion7(), cancellationToken);
        }

        http.Response.Cookies.Delete(RefreshCookie, Cookie(http));
        return Results.NoContent();
    }

    private static async Task<IResult> ChangePasswordAsync(
        PasswordRequest request,
        AccessService access,
        AuthenticationService authentication,
        AuthenticationOptions options,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!IsPlausibleLogin(request.UserName) || !IsPlausiblePassword(request.CurrentPassword, options)
            || await access.FindLoginAsync(request.UserName!, cancellationToken) is not { } login)
        {
            return InvalidCredentials();
        }

        var result = await authentication.ChangePasswordAsync(
            login.Office, login.User, request.CurrentPassword!, request.NewPassword ?? string.Empty,
            Guid.CreateVersion7(), cancellationToken);
        if (result.IsFailure)
        {
            return result.Error.Code == "auth.invalid_credentials"
                ? InvalidCredentials()
                : Problems.Result(StatusCodes.Status400BadRequest, result.Error);
        }

        // Todas as sessões caíram, inclusive a deste navegador.
        http.Response.Cookies.Delete(RefreshCookie, Cookie(http));
        return Results.NoContent();
    }

    private static IResult InvalidCredentials() =>
        Problems.Result(StatusCodes.Status401Unauthorized, "auth.invalid_credentials", "Invalid credentials.");

    private static bool IsPlausibleLogin(string? userName) =>
        userName is { Length: > 0 and <= 64 } && !userName.Any(char.IsControl) && IsWellFormed(userName);

    // Emoji é um par de surrogates e a criação o aceita; um surrogate solto não chega ao banco.
    private static bool IsWellFormed(string value)
    {
        for (var index = 0; index < value.Length;)
        {
            if (!Rune.TryGetRuneAt(value, index, out var rune))
            {
                return false;
            }

            index += rune.Utf16SequenceLength;
        }

        return true;
    }

    private static bool IsPlausiblePassword(string? password, AuthenticationOptions options) =>
        password is not null && password.Length <= options.MaximumPasswordLength;

    private static IResult SignedIn(
        HttpContext http,
        AccessTokens tokens,
        AuthenticationOptions options,
        SharedKernel.OfficeId officeId,
        SessionTokens session)
    {
        var cookie = Cookie(http);
        cookie.MaxAge = options.RefreshIdleTimeout;
        http.Response.Cookies.Append(RefreshCookie, session.RefreshToken, cookie);
        return Results.Ok(new
        {
            accessToken = tokens.Issue(officeId, session.UserId, session.SessionId),
            tokenType = "Bearer",
            expiresIn = (int)AccessTokens.Lifetime.TotalSeconds
        });
    }

    // Sem Secure só em http de loopback, onde o navegador não sairia da máquina.
    private static CookieOptions Cookie(HttpContext http) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = http.Request.IsHttps || !Guards.IsLoopbackName(http.Request.Host.Host),
        Path = "/auth",
        IsEssential = true
    };
}
