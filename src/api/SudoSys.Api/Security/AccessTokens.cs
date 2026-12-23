using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Api.Security;

/// <summary>
/// JWT HS256 de vida curta, só com <c>sub</c>, <c>office</c> e <c>sid</c> (além de emissor, audiência e
/// prazo). Permissões não vão no token: são lidas do banco a cada requisição.
/// </summary>
public sealed class AccessTokens(SymmetricSecurityKey key, TimeProvider time)
{
    public const string Issuer = "sudosys";
    public const string Audience = "sudosys-api";
    public const string OfficeClaim = "office";
    public const string SessionClaim = "sid";

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    private readonly JsonWebTokenHandler _handler = new() { SetDefaultTimesOnTokenCreation = false };

    public string Issue(OfficeId officeId, UserId userId, SessionId sessionId) =>
        _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Expires = time.GetUtcNow().UtcDateTime + Lifetime,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = userId.Value.ToString("N"),
                [OfficeClaim] = officeId.Value.ToString("N"),
                [SessionClaim] = sessionId.Value.ToString("N")
            },
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        });

    public void Configure(JwtBearerOptions options)
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = Issuer,
            ValidAudience = Audience,
            IssuerSigningKey = key,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateIssuerSigningKey = true,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            // Mesmo relógio das sessões, sem folga.
            LifetimeValidator = (_, expires, _, _) => expires is { } limit && time.GetUtcNow().UtcDateTime < limit
        };
        options.Events = new JwtBearerEvents { OnTokenValidated = CheckSessionAsync };
    }

    private static async Task CheckSessionAsync(TokenValidatedContext context)
    {
        var access = Read(context.Principal, JwtRegisteredClaimNames.Sub) is { } sub
            && Read(context.Principal, OfficeClaim) is { } office
            && Read(context.Principal, SessionClaim) is { } sid
            && UserId.From(sub) is { IsSuccess: true } userId
            && OfficeId.From(office) is { IsSuccess: true } officeId
            && SessionId.From(sid) is { IsSuccess: true } sessionId
                ? await context.HttpContext.RequestServices.GetRequiredService<AccessService>().ResolveAsync(
                    officeId.Value, userId.Value, sessionId.Value, context.HttpContext.RequestAborted)
                : null;
        if (access is null)
        {
            context.Fail("Session is not valid.");
            return;
        }

        context.HttpContext.SetAccess(access);
    }

    private static Guid? Read(ClaimsPrincipal? principal, string claim) =>
        Guid.TryParseExact(principal?.FindFirst(claim)?.Value, "N", out var value) ? value : null;
}
