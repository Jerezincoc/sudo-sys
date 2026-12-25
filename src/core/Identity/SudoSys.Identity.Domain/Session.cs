using SudoSys.SharedKernel;

namespace SudoSys.Identity.Domain;

public enum SessionRevocationReason
{
    Logout,
    RefreshTokenReused,
    PasswordChanged,
    UserNotEligible,
    PasswordRecovered,
    UserDeactivated,
    UserReactivated,
    PasswordReset
}

public sealed class Session
{
    private Session()
    {
    }

    public SessionId Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public UserId UserId { get; private init; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset IdleExpiresAt { get; private set; }

    public DateTimeOffset AbsoluteExpiresAt { get; private init; }

    public DateTimeOffset? RevokedAt { get; private set; }

    public SessionRevocationReason? RevokeReason { get; private set; }

    public static Session Open(
        OfficeId officeId,
        UserId userId,
        DateTimeOffset now,
        TimeSpan idleTimeout,
        TimeSpan absoluteLifetime)
    {
        var createdAt = now.ToUniversalTime();
        var session = new Session
        {
            Id = SessionId.New(),
            OfficeId = officeId,
            UserId = userId,
            CreatedAt = createdAt,
            AbsoluteExpiresAt = createdAt + absoluteLifetime
        };
        session.Extend(createdAt, idleTimeout);
        return session;
    }

    /// <summary>No instante exato do limite a sessão já está expirada.</summary>
    public bool IsActive(DateTimeOffset now) =>
        RevokedAt is null && now < IdleExpiresAt && now < AbsoluteExpiresAt;

    /// <summary>Renova a inatividade sem nunca passar do limite absoluto.</summary>
    public void Extend(DateTimeOffset now, TimeSpan idleTimeout)
    {
        var idle = now.ToUniversalTime() + idleTimeout;
        IdleExpiresAt = idle < AbsoluteExpiresAt ? idle : AbsoluteExpiresAt;
    }

    public void Revoke(DateTimeOffset now, SessionRevocationReason reason)
    {
        if (RevokedAt is not null)
        {
            return;
        }

        RevokedAt = now.ToUniversalTime();
        RevokeReason = reason;
    }
}
