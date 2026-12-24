using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Infrastructure;

/// <summary>Linha da visão <c>history_entries</c>, que junta as três trilhas do módulo.</summary>
internal sealed class HistoryRow
{
    public Guid Id { get; set; }

    public OfficeId OfficeId { get; set; }

    public required string Source { get; set; }

    public required string RecordType { get; set; }

    public Guid RecordId { get; set; }

    public CompanyId? CompanyId { get; set; }

    public Guid? EmploymentId { get; set; }

    public required string Operation { get; set; }

    public required string Field { get; set; }

    public string? ValueBefore { get; set; }

    public string? ValueAfter { get; set; }

    public Guid ChangedBy { get; set; }

    public DateTimeOffset ChangedAt { get; set; }
}
