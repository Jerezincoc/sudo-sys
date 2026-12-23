using SudoSys.SharedKernel;

namespace SudoSys.Identity.Domain;

/// <summary>Só o hash é guardado; o token em claro existe apenas na resposta a quem o pediu.</summary>
public sealed class RefreshToken
{
    private RefreshToken()
    {
        TokenHash = null!;
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public SessionId SessionId { get; private init; }

    public string TokenHash { get; private init; }

    public DateTimeOffset CreatedAt { get; private init; }

    public DateTimeOffset? ConsumedAt { get; private set; }

    public static RefreshToken Issue(OfficeId officeId, SessionId sessionId, string tokenHash, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        OfficeId = officeId,
        SessionId = sessionId,
        TokenHash = tokenHash,
        CreatedAt = now.ToUniversalTime()
    };

    public void Consume(DateTimeOffset now) => ConsumedAt ??= now.ToUniversalTime();
}
