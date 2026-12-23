using SudoSys.SharedKernel;

namespace SudoSys.Identity.Domain;

public enum AccessEventType
{
    LoginSucceeded,
    LoginFailed,
    LoginRequiresPasswordChange,
    AccountLocked,
    PasswordChanged,
    PasswordChangeFailed,
    RefreshTokenReused,
    SessionRevokedUserNotEligible,
    LoggedOut,
    OfficeSetUp,
    RecoveryCodeIssued,
    PasswordRecovered,
    PasswordRecoveryFailed
}

/// <summary>
/// Trilha de acesso, só de inserção. Não guarda IP, user-agent nem o login digitado (OD-015).
/// </summary>
public sealed class AccessEvent
{
    private AccessEvent()
    {
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public DateTimeOffset OccurredAt { get; private init; }

    public AccessEventType Type { get; private init; }

    public UserId? UserId { get; private init; }

    public UserId? ActorUserId { get; private init; }

    public SessionId? SessionId { get; private init; }

    public Guid CorrelationId { get; private init; }

    public static AccessEvent Record(
        OfficeId officeId,
        DateTimeOffset now,
        AccessEventType type,
        Guid correlationId,
        UserId? userId = null,
        UserId? actorUserId = null,
        SessionId? sessionId = null) => new()
        {
            Id = Guid.CreateVersion7(),
            OfficeId = officeId,
            OccurredAt = now.ToUniversalTime(),
            Type = type,
            CorrelationId = correlationId,
            UserId = userId,
            ActorUserId = actorUserId,
            SessionId = sessionId
        };
}
