using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

public sealed class Company
{
    public const int MaxLegalNameLength = 150;

    private Company()
    {
        LegalName = null!;
        Cnpj = null!;
    }

    public CompanyId Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public string LegalName { get; private set; }

    public Cnpj Cnpj { get; private set; }

    public static Result<Company> Create(OfficeId officeId, string? legalName, Cnpj cnpj)
    {
        ArgumentNullException.ThrowIfNull(cnpj);
        if (officeId.Value == Guid.Empty)
        {
            return Result.Failure<Company>(new Error("company.office_id.empty", "Company requires a valid office."));
        }

        var name = Text.Required(legalName, MaxLegalNameLength, "company.legal_name");
        return name.IsFailure
            ? Result.Failure<Company>(name.Error)
            : Result.Success(new Company { Id = CompanyId.New(), OfficeId = officeId, LegalName = name.Value, Cnpj = cnpj });
    }

    public RecordSnapshot Snapshot() => new(
        OfficeId, RecordType.Company, Id.Value, Id, [("legalName", LegalName), ("cnpj", Cnpj.Value)]);

    public Result Change(string? legalName, Cnpj cnpj)
    {
        ArgumentNullException.ThrowIfNull(cnpj);
        var name = Text.Required(legalName, MaxLegalNameLength, "company.legal_name");
        if (name.IsFailure)
        {
            return Result.Failure(name.Error);
        }

        LegalName = name.Value;
        Cnpj = cnpj;
        return Result.Success();
    }
}
