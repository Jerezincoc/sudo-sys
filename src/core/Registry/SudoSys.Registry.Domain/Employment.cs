using System.Globalization;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

/// <summary>Vínculo de uma pessoa com uma empresa; o histórico trabalhista é dele (OD-016).</summary>
public sealed class Employment
{
    public const int MaxJobTitleLength = 100;

    public const int MaxTerminationReasonLength = 500;

    private const decimal MaxSalary = 999_999_999.99m;
    private static readonly DateOnly EarliestAdmission = new(1900, 1, 1);

    private readonly List<SalaryRecord> _salaries = [];
    private readonly List<SalaryCorrection> _corrections = [];
    private readonly List<TerminationChange> _terminationChanges = [];

    private readonly List<Leave> _leaves = [];

    private Employment()
    {
    }

    public EmploymentId Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public CompanyId CompanyId { get; private init; }

    public PersonId PersonId { get; private init; }

    public DateOnly AdmissionDate { get; private set; }

    /// <summary>Último dia do vínculo; nulo enquanto não há desligamento (PD-003).</summary>
    public DateOnly? TerminationDate { get; private set; }

    public string? TerminationReason { get; private set; }

    /// <summary>Alterações feitas nesta unidade de trabalho; as já gravadas não são carregadas.</summary>
    public IReadOnlyCollection<TerminationChange> TerminationChanges => _terminationChanges;

    /// <summary>Muda a cada alteração do histórico, para a versão do vínculo mudar junto.</summary>
    public int SalaryRevision { get; private set; }

    public IReadOnlyCollection<SalaryRecord> Salaries => _salaries;

    /// <summary>Muda a cada lançamento de férias ou afastamento, para a versão do vínculo mudar junto.</summary>
    public int LeaveRevision { get; private set; }

    /// <summary>Férias e afastamentos, inclusive os cancelados.</summary>
    public IReadOnlyCollection<Leave> Leaves => _leaves;

    /// <summary>Correções feitas nesta unidade de trabalho; as já gravadas não são carregadas.</summary>
    public IReadOnlyCollection<SalaryCorrection> Corrections => _corrections;

    public Competencia AdmissionCompetence => CompetenceOf(AdmissionDate);

    public static Result<Employment> Create(
        Company company, Person person, DateOnly admissionDate, Money baseSalary, string? jobTitle,
        Authorship author)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(person);
        if (company.OfficeId != person.OfficeId)
        {
            return Result.Failure<Employment>(
                new Error("employment.other_office", "Company and person belong to different offices."));
        }

        if (admissionDate < EarliestAdmission)
        {
            return Result.Failure<Employment>(InvalidAdmission);
        }

        var employment = new Employment
        {
            Id = EmploymentId.New(),
            OfficeId = company.OfficeId,
            CompanyId = company.Id,
            PersonId = person.Id,
            AdmissionDate = admissionDate
        };
        var first = employment.ChangeSalary(employment.AdmissionCompetence, baseSalary, jobTitle, null, author);
        return first.IsFailure ? Result.Failure<Employment>(first.Error) : Result.Success(employment);
    }

    public RecordSnapshot Snapshot() => new(
        OfficeId, RecordType.Employment, Id.Value, CompanyId,
        [
            ("personId", PersonId.Value.ToString()),
            ("admissionDate", AdmissionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
        ]);

    /// <summary>Registro mais recente com início até a competência; antes do primeiro, o primeiro.</summary>
    public SalaryRecord SalaryAt(Competencia competence) =>
        _salaries.Where(record => record.EffectiveFrom <= competence).MaxBy(record => record.EffectiveFrom)
        ?? _salaries.MinBy(record => record.EffectiveFrom)
        ?? throw new InvalidOperationException("The salary history is not loaded.");

    /// <summary>Corrige a data de admissão; o primeiro registro acompanha a competência dela.</summary>
    public Result ChangeAdmission(DateOnly admissionDate, Authorship author)
    {
        if (admissionDate < EarliestAdmission)
        {
            return Result.Failure(InvalidAdmission);
        }

        if (admissionDate > TerminationDate)
        {
            return Result.Failure(new Error(
                "employment.admission_after_termination", "Admission cannot be after the termination date."));
        }

        if (admissionDate > AdmissionDate && Active.Any(leave =>
            leave.StartDate < admissionDate || leave.AcquisitionStart < admissionDate))
        {
            return Result.Failure(new Error(
                "employment.admission_conflicts_with_leave",
                "Admission cannot move past a recorded vacation or leave."));
        }

        var competence = CompetenceOf(admissionDate);
        if (competence != AdmissionCompetence)
        {
            var ordered = _salaries.OrderBy(record => record.EffectiveFrom).ToList();
            if (ordered.Count > 1 && ordered[1].EffectiveFrom <= competence)
            {
                return Result.Failure(new Error(
                    "salary.admission_conflicts_with_history",
                    "Admission cannot move to or past a later salary record."));
            }

            var first = ordered[0];
            _corrections.Add(first.Correct(competence, first.BaseSalary, first.JobTitle, null, author));
            SalaryRevision++;
        }

        AdmissionDate = admissionDate;
        return Result.Success();
    }

    /// <summary>
    /// Registra, corrige ou, com data nula, remove o desligamento, sempre com antes e depois (PD-019). Não apaga
    /// nada do histórico do vínculo (PD-003).
    /// </summary>
    public Result ChangeTermination(DateOnly? date, string? reason, Authorship author)
    {
        string? note = null;
        if (date is { } last)
        {
            if (last < AdmissionDate)
            {
                return Result.Failure(new Error(
                    "employment.termination_before_admission", "Termination cannot be before the admission date."));
            }

            var checkedReason = Text.Required(reason, MaxTerminationReasonLength, "employment.termination_reason");
            if (checkedReason.IsFailure)
            {
                return Result.Failure(checkedReason.Error);
            }

            note = checkedReason.Value;
            if (Active.Any(leave => leave.StartDate > last || leave.EndDate > last))
            {
                return Result.Failure(new Error(
                    "employment.termination_conflicts_with_leave",
                    "A recorded vacation or leave goes past the termination date."));
            }
        }

        if (date != TerminationDate || note != TerminationReason)
        {
            _terminationChanges.Add(TerminationChange.Of(this, date, note, author));
            TerminationDate = date;
            TerminationReason = note;
        }

        return Result.Success();
    }

    /// <summary>
    /// Vigência nova cria um registro; vigência já registrada é corrigida, com antes e depois (PD-019).
    /// </summary>
    public Result ChangeSalary(
        Competencia effectiveFrom, Money baseSalary, string? jobTitle, string? reason, Authorship author)
    {
        ArgumentNullException.ThrowIfNull(effectiveFrom);
        if (effectiveFrom < AdmissionCompetence)
        {
            return Result.Failure(new Error(
                "salary.effective_before_admission", "Effective month cannot be before the admission month."));
        }

        // Recusa fração de centavo em vez de arredondar salário informado.
        if (baseSalary.Amount <= 0 || baseSalary.Amount > MaxSalary || decimal.Round(baseSalary.Amount, 2) != baseSalary.Amount)
        {
            return Result.Failure(new Error(
                "employment.base_salary.invalid", "Base salary must be positive, with at most two decimals."));
        }

        var title = Text.Required(jobTitle, MaxJobTitleLength, "employment.job_title");
        if (title.IsFailure)
        {
            return Result.Failure(title.Error);
        }

        string? note = null;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            var checkedReason = Text.Required(reason, SalaryRecord.MaxReasonLength, "salary.reason");
            if (checkedReason.IsFailure)
            {
                return Result.Failure(checkedReason.Error);
            }

            note = checkedReason.Value;
        }

        var record = _salaries.SingleOrDefault(candidate => candidate.EffectiveFrom == effectiveFrom);
        if (record is null)
        {
            _salaries.Add(SalaryRecord.Create(this, effectiveFrom, baseSalary, title.Value, note, author));
        }
        else if (record.BaseSalary != baseSalary || record.JobTitle != title.Value
            || (note is not null && note != record.Reason))
        {
            _corrections.Add(record.Correct(effectiveFrom, baseSalary, title.Value, note, author));
        }
        else
        {
            return Result.Success();
        }

        SalaryRevision++;
        return Result.Success();
    }

    public Result<Leave> RecordLeave(LeaveData data, Authorship author)
    {
        var checkedData = CheckLeave(data, null);
        if (checkedData.IsFailure)
        {
            return Result.Failure<Leave>(checkedData.Error);
        }

        var leave = Leave.Create(this, checkedData.Value, author);
        _leaves.Add(leave);
        LeaveRevision++;
        return Result.Success(leave);
    }

    public Result ChangeLeave(Guid id, LeaveData data)
    {
        var found = FindActiveLeave(id);
        if (found.IsFailure)
        {
            return Result.Failure(found.Error);
        }

        var checkedData = CheckLeave(data, found.Value);
        if (checkedData.IsFailure)
        {
            return Result.Failure(checkedData.Error);
        }

        found.Value.Apply(checkedData.Value);
        LeaveRevision++;
        return Result.Success();
    }

    public Result CancelLeave(Guid id, string? reason)
    {
        var found = FindActiveLeave(id);
        if (found.IsFailure)
        {
            return Result.Failure(found.Error);
        }

        var checkedReason = Text.Required(reason, Leave.MaxNoteLength, "leave.cancellation_reason");
        if (checkedReason.IsFailure)
        {
            return Result.Failure(checkedReason.Error);
        }

        found.Value.Cancel(checkedReason.Value);
        LeaveRevision++;
        return Result.Success();
    }

    private IEnumerable<Leave> Active => _leaves.Where(leave => !leave.IsCancelled);

    private Result<Leave> FindActiveLeave(Guid id)
    {
        var leave = _leaves.SingleOrDefault(candidate => candidate.Id == id);
        if (leave is null)
        {
            return Result.Failure<Leave>(new Error("leave.not_found", "Leave not found."));
        }

        return leave.IsCancelled
            ? Result.Failure<Leave>(new Error("leave.cancelled", "A cancelled leave cannot change."))
            : Result.Success(leave);
    }

    // Devolve os dados já normalizados; <paramref name="current"/> fica fora das comparações.
    private Result<LeaveData> CheckLeave(LeaveData data, Leave? current)
    {
        static Result<LeaveData> Refuse(string code, string message) =>
            Result.Failure<LeaveData>(new Error(code, message));

        if (!LeaveReasons.Contains(data.Reason))
        {
            return Refuse("leave.reason.invalid", "Unknown leave reason.");
        }

        if (data.EndDate < data.StartDate)
        {
            return Refuse("leave.end_before_start", "The last day cannot be before the first.");
        }

        if (data.StartDate < AdmissionDate)
        {
            return Refuse("leave.before_admission", "A leave cannot start before the admission date.");
        }

        if (data.StartDate > TerminationDate || data.EndDate > TerminationDate)
        {
            return Refuse("leave.after_termination", "A leave cannot go past the termination date.");
        }

        string? note = null;
        if (!string.IsNullOrWhiteSpace(data.Note))
        {
            var checkedNote = Text.Required(data.Note, Leave.MaxNoteLength, "leave.note");
            if (checkedNote.IsFailure)
            {
                return Result.Failure<LeaveData>(checkedNote.Error);
            }

            note = checkedNote.Value;
        }

        var others = Active.Where(leave => leave != current).ToList();
        if (others.Any(leave => data.StartDate <= (leave.EndDate ?? DateOnly.MaxValue)
            && leave.StartDate <= (data.EndDate ?? DateOnly.MaxValue)))
        {
            return Refuse("leave.overlap", "The period overlaps another vacation or leave.");
        }

        var normalized = data with { Note = note };
        if (data.Reason != LeaveReasons.Vacation)
        {
            return data.AcquisitionStart is null && data.AcquisitionEnd is null && data.SoldDays == 0
                ? Result.Success(normalized)
                : Refuse("leave.vacation_fields_unexpected", "Only vacations have acquisition period and sold days.");
        }

        if (data.EndDate is not { } end)
        {
            return Refuse("vacation.end_required", "A vacation needs its last day.");
        }

        if (data.AcquisitionStart is not { } from || data.AcquisitionEnd is not { } to
            || from < AdmissionDate || to <= from || to >= from.AddYears(1))
        {
            return Refuse("vacation.acquisition_invalid", "The acquisition period is missing or invalid.");
        }

        // CLT, arts. 130 e 143: até 30 dias por período aquisitivo, dos quais no máximo um terço vendido.
        var days = end.DayNumber - data.StartDate.DayNumber + 1;
        var samePeriod = others.Where(leave => leave.IsVacation && leave.AcquisitionStart == from).ToList();
        if (data.SoldDays < 0 || data.SoldDays + samePeriod.Sum(leave => leave.SoldDays) > MaxSoldVacationDays)
        {
            return Refuse("vacation.sold_days_invalid", "At most 10 days of an acquisition period can be sold.");
        }

        return days + data.SoldDays + samePeriod.Sum(leave => leave.Days!.Value + leave.SoldDays) > MaxVacationDays
            ? Refuse("vacation.too_many_days", "An acquisition period has at most 30 days.")
            : Result.Success(normalized);
    }

    private const int MaxVacationDays = 30;
    private const int MaxSoldVacationDays = 10;

    private static Error InvalidAdmission => new("employment.admission_date.invalid", "Admission date is not valid.");

    private static Competencia CompetenceOf(DateOnly date) => Competencia.Create(date.Year, date.Month).Value;
}
