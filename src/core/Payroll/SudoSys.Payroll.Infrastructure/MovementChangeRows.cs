using SudoSys.Payroll.Application;
using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Infrastructure;

// Antes e depois em colunas: a trilha é consultável por SQL (AD-006). Sem "antes", o movimento foi criado.
internal sealed class MovementChangeRow
{
    public Guid Id { get; set; }

    public OfficeId OfficeId { get; set; }

    public Guid MovementId { get; set; }

    public Guid RunId { get; set; }

    public Guid EmploymentId { get; set; }

    public Guid AuthorId { get; set; }

    public DateTimeOffset ChangedAtUtc { get; set; }

    public int? BeforeDependents { get; set; }

    public Money? BeforeMonthSalary { get; set; }

    public string? BeforeMonthSalaryReason { get; set; }

    public bool? BeforeOffPayroll { get; set; }

    public string? BeforeOffPayrollReason { get; set; }

    public int AfterDependents { get; set; }

    public Money? AfterMonthSalary { get; set; }

    public string? AfterMonthSalaryReason { get; set; }

    public bool AfterOffPayroll { get; set; }

    public string? AfterOffPayrollReason { get; set; }

    public List<MovementChangeEntryRow> Entries { get; set; } = [];

    public static MovementChangeRow From(MovementChange change) => new()
    {
        Id = change.Id,
        OfficeId = change.OfficeId,
        MovementId = change.MovementId,
        RunId = change.RunId,
        EmploymentId = change.EmploymentId,
        AuthorId = change.AuthorId,
        ChangedAtUtc = change.ChangedAtUtc,
        BeforeDependents = change.Before?.Dependents,
        BeforeMonthSalary = change.Before?.MonthSalary,
        BeforeMonthSalaryReason = change.Before?.MonthSalaryReason,
        BeforeOffPayroll = change.Before?.OffPayroll,
        BeforeOffPayrollReason = change.Before?.OffPayrollReason,
        AfterDependents = change.After.Dependents,
        AfterMonthSalary = change.After.MonthSalary,
        AfterMonthSalaryReason = change.After.MonthSalaryReason,
        AfterOffPayroll = change.After.OffPayroll,
        AfterOffPayrollReason = change.After.OffPayrollReason,
        Entries =
        [
            .. Rows(change.OfficeId, change.Before?.Entries ?? [], before: true),
            .. Rows(change.OfficeId, change.After.Entries, before: false)
        ]
    };

    public MovementChangeView View(
        PayrollRun run, ILookup<(Guid ChangeId, bool Before), MovementChangeEntryRow> entries)
    {
        IReadOnlyList<EntryContent> Side(bool before) =>
        [
            .. entries[(Id, before)].Select(entry => new EntryContent(
                entry.Description, entry.Type, entry.Amount, entry.Inss, entry.Irrf, entry.Fgts))
        ];

        return new MovementChangeView(
            Id, RunId, run.CompanyId.Value, run.Competence.ToString(), EmploymentId, AuthorId, ChangedAtUtc,
            BeforeDependents is { } dependents
                ? new MovementSnapshot(
                    dependents, BeforeMonthSalary, BeforeMonthSalaryReason, BeforeOffPayroll == true,
                    BeforeOffPayrollReason, Side(true))
                : null,
            new MovementSnapshot(
                AfterDependents, AfterMonthSalary, AfterMonthSalaryReason, AfterOffPayroll, AfterOffPayrollReason,
                Side(false)));
    }

    private static IEnumerable<MovementChangeEntryRow> Rows(
        OfficeId officeId, IReadOnlyList<EntryContent> entries, bool before) =>
        entries.Select((entry, position) => new MovementChangeEntryRow
        {
            Id = Guid.CreateVersion7(),
            OfficeId = officeId,
            BeforeChange = before,
            Position = position,
            Description = entry.Description,
            Type = entry.Type,
            Amount = entry.Amount,
            Inss = entry.Inss,
            Irrf = entry.Irrf,
            Fgts = entry.Fgts
        });
}

internal sealed class MovementChangeEntryRow
{
    public Guid Id { get; set; }

    public OfficeId OfficeId { get; set; }

    public Guid ChangeId { get; set; }

    public bool BeforeChange { get; set; }

    public int Position { get; set; }

    public required string Description { get; set; }

    public EntryType Type { get; set; }

    public Money Amount { get; set; }

    public bool Inss { get; set; }

    public bool Irrf { get; set; }

    public bool Fgts { get; set; }
}
