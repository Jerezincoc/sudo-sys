using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

/// <summary>Vínculo de uma pessoa com uma empresa; o histórico trabalhista é dele (OD-016).</summary>
public sealed class Employment
{
    public const int MaxJobTitleLength = 100;

    private const decimal MaxSalary = 999_999_999.99m;
    private static readonly DateOnly EarliestAdmission = new(1900, 1, 1);

    private Employment() => JobTitle = null!;

    public EmploymentId Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public CompanyId CompanyId { get; private init; }

    public PersonId PersonId { get; private init; }

    public DateOnly AdmissionDate { get; private set; }

    public Money BaseSalary { get; private set; }

    public string JobTitle { get; private set; }

    public static Result<Employment> Create(
        Company company, Person person, DateOnly admissionDate, Money baseSalary, string? jobTitle)
    {
        ArgumentNullException.ThrowIfNull(company);
        ArgumentNullException.ThrowIfNull(person);
        if (company.OfficeId != person.OfficeId)
        {
            return Result.Failure<Employment>(
                new Error("employment.other_office", "Company and person belong to different offices."));
        }

        var employment = new Employment
        {
            Id = EmploymentId.New(),
            OfficeId = company.OfficeId,
            CompanyId = company.Id,
            PersonId = person.Id
        };
        var changed = employment.Change(admissionDate, baseSalary, jobTitle);
        return changed.IsFailure ? Result.Failure<Employment>(changed.Error) : Result.Success(employment);
    }

    public Result Change(DateOnly admissionDate, Money baseSalary, string? jobTitle)
    {
        if (admissionDate < EarliestAdmission)
        {
            return Result.Failure(new Error("employment.admission_date.invalid", "Admission date is not valid."));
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

        AdmissionDate = admissionDate;
        BaseSalary = baseSalary;
        JobTitle = title.Value;
        return Result.Success();
    }
}
