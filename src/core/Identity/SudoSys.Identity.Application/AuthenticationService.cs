using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Application;

/// <summary>
/// Núcleo de autenticação (PROP-003). Recebe o par (escritório, usuário) já resolvido. Em qualquer
/// dúvida nega, e nada é devolvido antes de gravado.
/// </summary>
public sealed class AuthenticationService(
    IAuthenticationStoreFactory stores,
    IPasswordHasher hasher,
    TimeProvider time,
    AuthenticationOptions options)
{
    private static readonly Error InvalidCredentials =
        new("auth.invalid_credentials", "Invalid credentials.");

    private static readonly Error InvalidRefreshToken =
        new("auth.invalid_refresh_token", "Invalid refresh token.");

    // Gravações de segurança não usam o token de quem chama: desistir não desfaz o que já se descobriu.
    private static readonly TimeSpan SecurityWriteTimeout = TimeSpan.FromSeconds(5);

    public Task<Result<LoginOutcome>> LoginAsync(
        OfficeId officeId,
        UserId userId,
        string password,
        Guid correlationId,
        CancellationToken cancellationToken)
    {
        var denied = Result.Failure<LoginOutcome>(InvalidCredentials);
        if (officeId.Value == Guid.Empty)
        {
            return Task.FromResult(denied);
        }

        var check = new PasswordCheck(hasher, password);
        return RetryAsync(officeId, denied, async store =>
        {
            var user = await CheckCredentialsAsync(
                store, officeId, userId, check, AccessEventType.LoginFailed, correlationId, cancellationToken);
            if (user is null)
            {
                return denied;
            }

            var now = time.GetUtcNow();
            store.ForceUpdate(user);
            if (user.MustChangePassword)
            {
                store.Add(AccessEvent.Record(
                    officeId, now, AccessEventType.LoginRequiresPasswordChange, correlationId, user.Id, user.Id));
                await store.SaveChangesAsync(cancellationToken);
                return Result.Success(LoginOutcome.ChangePasswordFirst());
            }

            var session = Session.Open(
                officeId, user.Id, now, options.RefreshIdleTimeout, options.SessionAbsoluteLifetime);
            store.Add(session);
            var tokens = IssueRefreshToken(store, session, now);
            store.Add(AccessEvent.Record(
                officeId, now, AccessEventType.LoginSucceeded, correlationId, user.Id, user.Id, session.Id));
            await store.SaveChangesAsync(cancellationToken);
            return Result.Success(LoginOutcome.SignedIn(tokens));
        });
    }

    /// <summary>Consome o token apresentado e devolve o próximo da mesma sessão.</summary>
    public Task<Result<SessionTokens>> RefreshAsync(
        string refreshToken,
        Guid correlationId,
        CancellationToken cancellationToken)
    {
        var denied = Result.Failure<SessionTokens>(InvalidRefreshToken);
        if (!RefreshTokenFormat.TryReadOffice(refreshToken, out var officeId))
        {
            return Task.FromResult(denied);
        }

        var tries = 0;
        return RetryAsync(officeId, denied, async store =>
        {
            // Depois de um conflito, a releitura pode revelar reuso e não pode ser abandonada.
            using var own = tries++ > 0 ? new CancellationTokenSource(SecurityWriteTimeout) : null;
            var read = own?.Token ?? cancellationToken;
            var (token, session) = await FindTokenAsync(store, refreshToken, revoking: false, read);
            if (token is null || session is null)
            {
                return denied;
            }

            var now = time.GetUtcNow();
            if (token.ConsumedAt is not null)
            {
                await RevokeAsync(
                    store, session, SessionRevocationReason.RefreshTokenReused,
                    AccessEventType.RefreshTokenReused, correlationId);
                return denied;
            }

            if (!session.IsActive(now))
            {
                return denied;
            }

            var user = await store.FindUserAsync(session.UserId, read);
            // O bloqueio por falhas não derruba sessão aberta: só desativação ou troca pendente.
            if (user is null || user.Status == UserStatus.Deactivated || user.MustChangePassword)
            {
                await RevokeAsync(
                    store, session, SessionRevocationReason.UserNotEligible,
                    AccessEventType.SessionRevokedUserNotEligible, correlationId);
                return denied;
            }

            token.Consume(now);
            session.Extend(now, options.RefreshIdleTimeout);
            // Toda rotação passa pela versão da sessão, que também guarda revogações concorrentes.
            store.ForceUpdate(session);
            var tokens = IssueRefreshToken(store, session, now);
            await store.SaveChangesAsync(read);
            return Result.Success(tokens);
        });
    }

    /// <summary>Idempotente: token desconhecido ou sessão já revogada também é sucesso.</summary>
    public async Task<Result> LogoutAsync(string refreshToken, Guid correlationId, CancellationToken cancellationToken)
    {
        if (!RefreshTokenFormat.TryReadOffice(refreshToken, out var officeId))
        {
            return Result.Success();
        }

        await using var store = stores.Open(officeId);
        var (token, session) = await FindTokenAsync(store, refreshToken, revoking: true, cancellationToken);
        if (token is null || session is null || session.RevokedAt is not null)
        {
            return Result.Success();
        }

        var (reason, type) = token.ConsumedAt is null
            ? (SessionRevocationReason.Logout, AccessEventType.LoggedOut)
            : (SessionRevocationReason.RefreshTokenReused, AccessEventType.RefreshTokenReused);
        await RevokeAsync(store, session, reason, type, correlationId);
        return Result.Success();
    }

    /// <summary>
    /// Também é a troca obrigatória do primeiro acesso: exige a senha atual, com o mesmo bloqueio do
    /// login, e não abre sessão.
    /// </summary>
    public Task<Result> ChangePasswordAsync(
        OfficeId officeId,
        UserId userId,
        string currentPassword,
        string newPassword,
        Guid correlationId,
        CancellationToken cancellationToken)
    {
        var denied = Result.Failure(InvalidCredentials);
        if (officeId.Value == Guid.Empty)
        {
            return Task.FromResult(denied);
        }

        if (newPassword is null || newPassword.EnumerateRunes().Count() < options.MinimumPasswordLength)
        {
            return Task.FromResult(Result.Failure(new Error(
                "auth.password_too_short",
                $"Password must have at least {options.MinimumPasswordLength} characters.")));
        }

        if (string.Equals(newPassword, currentPassword, StringComparison.Ordinal))
        {
            return Task.FromResult(Result.Failure(
                new Error("auth.password_unchanged", "New password must differ from the current one.")));
        }

        var check = new PasswordCheck(hasher, currentPassword);
        string? newHash = null;
        return RetryAsync(officeId, denied, async store =>
        {
            var user = await CheckCredentialsAsync(
                store, officeId, userId, check, AccessEventType.PasswordChangeFailed, correlationId,
                cancellationToken);
            if (user is null)
            {
                return denied;
            }

            var changed = user.ChangePassword(newHash ??= hasher.Hash(newPassword));
            if (changed.IsFailure)
            {
                return denied;
            }

            // A versão do usuário, gravada junto, denuncia sessão aberta depois desta leitura.
            var now = time.GetUtcNow();
            foreach (var session in await store.ListUnrevokedSessionsAsync(user.Id, cancellationToken))
            {
                session.Revoke(now, SessionRevocationReason.PasswordChanged);
            }

            store.Add(AccessEvent.Record(
                officeId, now, AccessEventType.PasswordChanged, correlationId, user.Id, user.Id));
            await store.SaveChangesAsync(cancellationToken);
            return Result.Success();
        });
    }

    private static async Task<(RefreshToken?, Session?)> FindTokenAsync(
        IAuthenticationStore store, string refreshToken, bool revoking, CancellationToken cancellationToken)
    {
        var token = await store.FindRefreshTokenAsync(RefreshTokenFormat.Hash(refreshToken), cancellationToken);
        if (token is null)
        {
            return (null, null);
        }

        // Com um token consumido, ou num logout, a revogação já está decidida.
        using var own = revoking || token.ConsumedAt is not null
            ? new CancellationTokenSource(SecurityWriteTimeout)
            : null;
        return (token, await store.FindSessionAsync(token.SessionId, own?.Token ?? cancellationToken));
    }

    private async Task RevokeAsync(
        IAuthenticationStore store,
        Session session,
        SessionRevocationReason reason,
        AccessEventType type,
        Guid correlationId)
    {
        var now = time.GetUtcNow();
        var accessEvent = AccessEvent.Record(
            session.OfficeId, now, type, correlationId, session.UserId, sessionId: session.Id);
        using var write = new CancellationTokenSource(SecurityWriteTimeout);
        await store.RevokeSessionAsync(session.Id, reason, now, accessEvent, write.Token);
    }

    /// <summary>
    /// Devolve o usuário com a senha conferida e o contador zerado, ainda por gravar. Nulo quando a
    /// tentativa foi negada, e então a negativa já está gravada.
    /// </summary>
    private async Task<User?> CheckCredentialsAsync(
        IAuthenticationStore store,
        OfficeId officeId,
        UserId userId,
        PasswordCheck check,
        AccessEventType failure,
        Guid correlationId,
        CancellationToken cancellationToken)
    {
        // Senha já recusada numa tentativa anterior: a releitura faz parte de registrar a falha.
        using var own = check.Failed ? new CancellationTokenSource(SecurityWriteTimeout) : null;
        var user = await store.FindUserAsync(userId, own?.Token ?? cancellationToken);
        var matches = check.Matches(user?.PasswordHash);
        var now = time.GetUtcNow();
        var allowed = user?.PasswordHash is not null && user.CanAuthenticate(now);
        if (allowed && matches && user!.RegisterSuccessfulLogin(now).IsSuccess)
        {
            return user;
        }

        store.Add(AccessEvent.Record(officeId, now, failure, correlationId, user?.Id));
        // Bloqueado ou desativado não conta: a falha só soma para quem ainda poderia entrar.
        if (allowed && !matches && user!.RegisterFailedLogin(now, options.Lockout).IsSuccess
            && user.Status == UserStatus.Locked)
        {
            store.Add(AccessEvent.Record(officeId, now, AccessEventType.AccountLocked, correlationId, user.Id));
        }

        using var write = new CancellationTokenSource(SecurityWriteTimeout);
        await store.SaveChangesAsync(write.Token);
        return null;
    }

    private static SessionTokens IssueRefreshToken(IAuthenticationStore store, Session session, DateTimeOffset now)
    {
        var token = RefreshTokenFormat.New(session.OfficeId);
        store.Add(RefreshToken.Issue(session.OfficeId, session.Id, RefreshTokenFormat.Hash(token), now));
        return new SessionTokens(session.Id, session.UserId, token);
    }

    // Um conflito significa que outra gravação venceu: relê e reavalia. Uma tentativa a mais que o
    // limite de falhas basta para que falhas simultâneas sejam todas contadas até o bloqueio.
    private async Task<T> RetryAsync<T>(OfficeId officeId, T exhausted, Func<IAuthenticationStore, Task<T>> attempt)
    {
        for (var tries = 0; tries <= options.Lockout.MaxFailedAttempts; tries++)
        {
            await using var store = stores.Open(officeId);
            try
            {
                return await attempt(store);
            }
            catch (ConcurrencyConflictException)
            {
                // A unidade de trabalho é descartada; nada dela foi gravado.
            }
        }

        return exhausted;
    }

    /// <summary>Só repete o hash, que é caro, se a senha guardada mudou entre as tentativas.</summary>
    private sealed class PasswordCheck(IPasswordHasher hasher, string? password)
    {
        private string? _hash;
        private bool? _matches;

        public bool Failed => _matches == false;

        public bool Matches(string? hash)
        {
            if (_matches is null || !string.Equals(_hash, hash, StringComparison.Ordinal))
            {
                _hash = hash;
                _matches = hasher.Verify(hash, password ?? string.Empty);
            }

            return _matches.Value;
        }
    }
}
