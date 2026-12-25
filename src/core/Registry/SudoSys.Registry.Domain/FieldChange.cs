using SudoSys.SharedKernel;

namespace SudoSys.Registry.Domain;

public enum RecordType
{
    Company,
    Person,
    Employment,
    Leave
}

public enum ChangeOperation
{
    Created,
    Updated
}

/// <summary>
/// Os campos auditados de um registro num instante, já em texto. Salário e desligamento têm trilha própria e
/// ficam de fora.
/// </summary>
public sealed record RecordSnapshot(
    OfficeId OfficeId, RecordType RecordType, Guid RecordId, CompanyId? CompanyId,
    IReadOnlyList<(string Field, string Value)> Fields);

/// <summary>Trilha de um campo do cadastro: antes, depois, autor e hora UTC; só é inserida (PD-019).</summary>
public sealed class FieldChange
{
    private FieldChange()
    {
        Field = null!;
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public RecordType RecordType { get; private init; }

    public Guid RecordId { get; private init; }

    /// <summary>Nulo para a pessoa, que é do Escritório e pode ter vínculo em várias empresas.</summary>
    public CompanyId? CompanyId { get; private init; }

    public ChangeOperation Operation { get; private init; }

    public string Field { get; private init; }

    public string? Before { get; private init; }

    public string? After { get; private init; }

    public Guid ChangedBy { get; private init; }

    public DateTimeOffset ChangedAt { get; private init; }

    /// <summary>Um item por campo que mudou; sem <paramref name="before"/>, o registro está sendo criado.</summary>
    public static IReadOnlyList<FieldChange> Between(RecordSnapshot? before, RecordSnapshot after, Authorship author)
    {
        ArgumentNullException.ThrowIfNull(after);
        var previous = before?.Fields.ToDictionary(field => field.Field, field => field.Value);
        return [.. after.Fields
            .Where(field => previous is null || previous[field.Field] != field.Value)
            .Select(field => new FieldChange
            {
                Id = Guid.CreateVersion7(),
                OfficeId = after.OfficeId,
                RecordType = after.RecordType,
                RecordId = after.RecordId,
                CompanyId = after.CompanyId,
                Operation = before is null ? ChangeOperation.Created : ChangeOperation.Updated,
                Field = field.Field,
                Before = previous?[field.Field],
                After = field.Value,
                ChangedBy = author.UserId,
                ChangedAt = author.At.ToUniversalTime()
            })];
    }
}
