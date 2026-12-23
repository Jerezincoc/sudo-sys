using SudoSys.Identity.Domain;

namespace SudoSys.Identity.Application;

/// <summary>Classe e não record para o token nunca aparecer em <c>ToString</c>.</summary>
public sealed class SessionTokens(SessionId sessionId, UserId userId, string refreshToken)
{
    public SessionId SessionId { get; } = sessionId;

    public UserId UserId { get; } = userId;

    public string RefreshToken { get; } = refreshToken;
}

/// <summary>Sem <see cref="Tokens"/> quando a senha precisa ser trocada antes: não há sessão.</summary>
public sealed class LoginOutcome
{
    private LoginOutcome(SessionTokens? tokens) => Tokens = tokens;

    public SessionTokens? Tokens { get; }

    public bool PasswordChangeRequired => Tokens is null;

    internal static LoginOutcome ChangePasswordFirst() => new(null);

    internal static LoginOutcome SignedIn(SessionTokens tokens) => new(tokens);
}
