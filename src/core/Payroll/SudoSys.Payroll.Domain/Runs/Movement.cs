using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Runs;

/// <summary>Uma linha de lançamento gravada.</summary>
public sealed class MovementEntry
{
    private MovementEntry() => Description = null!;

    internal MovementEntry(OfficeId officeId, int position, EntryContent content)
    {
        Id = Guid.CreateVersion7();
        OfficeId = officeId;
        Position = position;
        (Description, Type, Amount, Inss, Irrf, Fgts) = content;
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public int Position { get; private init; }

    public string Description { get; private init; }

    public EntryType Type { get; private init; }

    public Money Amount { get; private init; }

    public bool Inss { get; private init; }

    public bool Irrf { get; private init; }

    public bool Fgts { get; private init; }

    public EntryContent Content => new(Description, Type, Amount, Inss, Irrf, Fgts);
}

/// <summary>Antes e depois de uma gravação (PD-019). Só se acrescenta, nunca se altera.</summary>
public sealed record MovementChange(
    Guid Id,
    OfficeId OfficeId,
    Guid MovementId,
    Guid RunId,
    Guid EmploymentId,
    Guid AuthorId,
    DateTimeOffset ChangedAtUtc,
    MovementContent? Before,
    MovementContent After);

/// <summary>
/// Movimento de um vínculo numa folha (PD-010). O vínculo é do Cadastro: aqui só se guarda o
/// identificador (OD-013).
/// </summary>
public sealed class Movement
{
    private readonly List<MovementEntry> _entries = [];

    private Movement()
    {
    }

    public Guid Id { get; private init; }

    public OfficeId OfficeId { get; private init; }

    public Guid RunId { get; private init; }

    public Guid EmploymentId { get; private init; }

    public int Dependents { get; private set; }

    public Money? MonthSalary { get; private set; }

    public string? MonthSalaryReason { get; private set; }

    public bool OffPayroll { get; private set; }

    public string? OffPayrollReason { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public IReadOnlyList<MovementEntry> Entries => _entries;

    public MovementContent Content => new(
        Dependents, MonthSalary, MonthSalaryReason, OffPayroll, OffPayrollReason,
        [.. _entries.OrderBy(entry => entry.Position).Select(entry => entry.Content)]);

    public static (Movement Movement, MovementChange Change) Create(
        PayrollRun run, Guid employmentId, MovementContent content, Guid authorId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(content);
        var movement = new Movement
        {
            Id = Guid.CreateVersion7(),
            OfficeId = run.OfficeId,
            RunId = run.Id,
            EmploymentId = employmentId
        };
        movement.Apply(content, now);
        return (movement, movement.Record(null, authorId));
    }

    /// <summary>Nulo quando nada mudou: não há o que registrar.</summary>
    public MovementChange? Change(MovementContent content, Guid authorId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(content);
        var before = Content;
        if (before == content)
        {
            return null;
        }

        Apply(content, now);
        return Record(before, authorId);
    }

    private void Apply(MovementContent content, DateTimeOffset now)
    {
        Dependents = content.Dependents;
        MonthSalary = content.MonthSalary;
        MonthSalaryReason = content.MonthSalaryReason;
        OffPayroll = content.OffPayroll;
        OffPayrollReason = content.OffPayrollReason;
        UpdatedAtUtc = now.ToUniversalTime();
        _entries.Clear();
        _entries.AddRange(content.Entries.Select((entry, position) => new MovementEntry(OfficeId, position, entry)));
    }

    private MovementChange Record(MovementContent? before, Guid authorId) => new(
        Guid.CreateVersion7(), OfficeId, Id, RunId, EmploymentId, authorId, UpdatedAtUtc, before, Content);
}
