using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

/// <summary>Trilha do desligamento: registro, correção ou remoção; só é inserida (PD-019).</summary>
public sealed class TerminationChange
{
    private TerminationChange()
    {
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public EmploymentId EmploymentId { get; private init; }

    public DateOnly? DateBefore { get; private init; }

    public DateOnly? DateAfter { get; private init; }

    public string? ReasonBefore { get; private init; }

    public string? ReasonAfter { get; private init; }

    public Guid ChangedBy { get; private init; }

    public DateTimeOffset ChangedAt { get; private init; }

    internal static TerminationChange Of(
        Employment employment, DateOnly? date, string? reason, Authorship author) => new()
        {
            Id = Guid.CreateVersion7(),
            OfficeId = employment.OfficeId,
            EmploymentId = employment.Id,
            DateBefore = employment.TerminationDate,
            DateAfter = date,
            ReasonBefore = employment.TerminationReason,
            ReasonAfter = reason,
            ChangedBy = author.UserId,
            ChangedAt = author.At
        };
}
