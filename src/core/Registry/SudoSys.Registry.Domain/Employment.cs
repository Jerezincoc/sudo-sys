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

    private static Error InvalidAdmission => new("employment.admission_date.invalid", "Admission date is not valid.");

    private static Competencia CompetenceOf(DateOnly date) => Competencia.Create(date.Year, date.Month).Value;
}
