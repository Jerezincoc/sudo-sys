using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

/// <summary>Quem fez e quando (PD-019); o instante é UTC (OD-014).</summary>
public readonly record struct Authorship(Guid UserId, DateTimeOffset At);

/// <summary>Salário e cargo que valem a partir de uma competência, até o registro seguinte (PD-004).</summary>
public sealed class SalaryRecord
{
    public const int MaxReasonLength = 500;

    private SalaryRecord()
    {
        EffectiveFrom = null!;
        JobTitle = null!;
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public EmploymentId EmploymentId { get; private init; }

    public Competencia EffectiveFrom { get; private set; }

    public Money BaseSalary { get; private set; }

    public string JobTitle { get; private set; }

    public string? Reason { get; private set; }

    /// <summary>Nulo nos registros criados pela migração, que não têm autor.</summary>
    public Guid? CreatedBy { get; private init; }

    public DateTimeOffset CreatedAt { get; private init; }

    internal static SalaryRecord Create(
        Employment employment, Competencia effectiveFrom, Money baseSalary, string jobTitle, string? reason,
        Authorship author) => new()
        {
            Id = Guid.CreateVersion7(),
            OfficeId = employment.OfficeId,
            EmploymentId = employment.Id,
            EffectiveFrom = effectiveFrom,
            BaseSalary = baseSalary,
            JobTitle = jobTitle,
            Reason = reason,
            CreatedBy = author.UserId,
            CreatedAt = author.At
        };

    /// <summary>Muda o próprio registro e devolve o antes e depois, que precisa ser gravado.</summary>
    internal SalaryCorrection Correct(
        Competencia effectiveFrom, Money baseSalary, string jobTitle, string? reason, Authorship author)
    {
        var correction = SalaryCorrection.Of(this, effectiveFrom, baseSalary, jobTitle, reason ?? Reason, author);
        EffectiveFrom = effectiveFrom;
        BaseSalary = baseSalary;
        JobTitle = jobTitle;
        Reason = reason ?? Reason;
        return correction;
    }
}

/// <summary>Trilha de uma correção; só é inserida, nunca alterada (PD-019).</summary>
public sealed class SalaryCorrection
{
    private SalaryCorrection()
    {
        EffectiveFromBefore = null!;
        EffectiveFromAfter = null!;
        JobTitleBefore = null!;
        JobTitleAfter = null!;
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public EmploymentId EmploymentId { get; private init; }

    public Guid SalaryRecordId { get; private init; }

    public Competencia EffectiveFromBefore { get; private init; }

    public Competencia EffectiveFromAfter { get; private init; }

    public Money SalaryBefore { get; private init; }

    public Money SalaryAfter { get; private init; }

    public string JobTitleBefore { get; private init; }

    public string JobTitleAfter { get; private init; }

    public string? ReasonBefore { get; private init; }

    public string? ReasonAfter { get; private init; }

    public Guid ChangedBy { get; private init; }

    public DateTimeOffset ChangedAt { get; private init; }

    internal static SalaryCorrection Of(
        SalaryRecord record, Competencia effectiveFrom, Money baseSalary, string jobTitle, string? reason,
        Authorship author) => new()
        {
            Id = Guid.CreateVersion7(),
            OfficeId = record.OfficeId,
            EmploymentId = record.EmploymentId,
            SalaryRecordId = record.Id,
            EffectiveFromBefore = record.EffectiveFrom,
            EffectiveFromAfter = effectiveFrom,
            SalaryBefore = record.BaseSalary,
            SalaryAfter = baseSalary,
            JobTitleBefore = record.JobTitle,
            JobTitleAfter = jobTitle,
            ReasonBefore = record.Reason,
            ReasonAfter = reason,
            ChangedBy = author.UserId,
            ChangedAt = author.At
        };
}
