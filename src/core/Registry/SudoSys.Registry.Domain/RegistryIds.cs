using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

public readonly record struct PersonId
{
    private PersonId(Guid value) => Value = value;

    public Guid Value { get; }

    public static PersonId New() => new(Guid.CreateVersion7());

    public static Result<PersonId> From(Guid value) => value == Guid.Empty
        ? Result.Failure<PersonId>(new Error("person_id.empty", "Person identifier cannot be empty."))
        : Result.Success(new PersonId(value));
}

public readonly record struct EmploymentId
{
    private EmploymentId(Guid value) => Value = value;

    public Guid Value { get; }

    public static EmploymentId New() => new(Guid.CreateVersion7());

    public static Result<EmploymentId> From(Guid value) => value == Guid.Empty
        ? Result.Failure<EmploymentId>(new Error("employment_id.empty", "Employment identifier cannot be empty."))
        : Result.Success(new EmploymentId(value));
}
