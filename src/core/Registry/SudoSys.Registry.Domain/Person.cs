using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

/// <summary>Dados pessoais, separados do vínculo e reutilizáveis no Escritório (OD-016).</summary>
public sealed class Person
{
    public const int MaxNameLength = 150;

    private Person()
    {
        Name = null!;
        Cpf = null!;
    }

    public PersonId Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public string Name { get; private set; }

    public Cpf Cpf { get; private set; }

    public static Result<Person> Create(OfficeId officeId, string? name, Cpf cpf)
    {
        ArgumentNullException.ThrowIfNull(cpf);
        if (officeId.Value == Guid.Empty)
        {
            return Result.Failure<Person>(new Error("person.office_id.empty", "Person requires a valid office."));
        }

        var normalized = NormalizeName(name);
        return normalized.IsFailure
            ? Result.Failure<Person>(normalized.Error)
            : Result.Success(new Person { Id = PersonId.New(), OfficeId = officeId, Name = normalized.Value, Cpf = cpf });
    }

    public RecordSnapshot Snapshot() => new(
        OfficeId, RecordType.Person, Id.Value, null, [("name", Name), ("cpf", Cpf.Value)]);

    public Result Change(string? name, Cpf cpf)
    {
        ArgumentNullException.ThrowIfNull(cpf);
        var normalized = NormalizeName(name);
        if (normalized.IsFailure)
        {
            return Result.Failure(normalized.Error);
        }

        Name = normalized.Value;
        Cpf = cpf;
        return Result.Success();
    }

    /// <summary>Se o nome informado é o desta pessoa, ignorando caixa e espaços nas pontas.</summary>
    public bool IsNamed(string? name) => string.Equals(Name, name?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static Result<string> NormalizeName(string? name) => Text.Required(name, MaxNameLength, "person.name");
}
