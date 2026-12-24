using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Infrastructure;

internal enum JobStatus
{
    Running,
    Succeeded,
    Failed,
    Interrupted
}

internal sealed class CalculationJobRow
{
    public Guid Id { get; set; }

    public OfficeId OfficeId { get; set; }

    public Guid RunId { get; set; }

    public required string IdempotencyKey { get; set; }

    public required string SelectionHash { get; set; }

    public JobStatus Status { get; set; }

    /// <summary>Para onde a folha volta se o job não concluir.</summary>
    public RunState PreviousState { get; set; }

    public Guid RequestedBy { get; set; }

    public DateTimeOffset StartedAtUtc { get; set; }

    public DateTimeOffset? FinishedAtUtc { get; set; }

    public int Calculated { get; set; }

    public int Unchanged { get; set; }

    public int Blocked { get; set; }

    public int OffPayroll { get; set; }

    public string? ErrorCode { get; set; }
}

/// <summary>Um resultado gravado. Depois de inserido, só recebe a marca de substituído.</summary>
internal sealed class CalculationRow
{
    public Guid Id { get; set; }

    public OfficeId OfficeId { get; set; }

    public Guid RunId { get; set; }

    public Guid EmploymentId { get; set; }

    public Guid JobId { get; set; }

    public required string Fingerprint { get; set; }

    public Money Salary { get; set; }

    public bool MonthSalaryInformed { get; set; }

    public int Dependents { get; set; }

    public Competencia PaymentMonth { get; set; } = null!;

    public DateOnly AdmissionDate { get; set; }

    public int RoundingDecimals { get; set; }

    public MidpointRounding RoundingMode { get; set; }

    public required string EngineVersion { get; set; }

    public bool UsedSimplifiedDiscount { get; set; }

    public Money Earnings { get; set; }

    public Money Deductions { get; set; }

    public Money Inss { get; set; }

    public Money Irrf { get; set; }

    public Money Net { get; set; }

    public Money Fgts { get; set; }

    public Money InssBase { get; set; }

    public Money IrrfBase { get; set; }

    public Money FgtsBase { get; set; }

    public Competencia InssTableFrom { get; set; } = null!;

    public required string InssTableSource { get; set; }

    public Competencia IrrfTableFrom { get; set; } = null!;

    public required string IrrfTableSource { get; set; }

    public Competencia FgtsTableFrom { get; set; } = null!;

    public required string FgtsTableSource { get; set; }

    public Guid CreatedBy { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset? ReplacedAtUtc { get; set; }

    public List<CalculationLineRow> Lines { get; set; } = [];

    public List<CalculationStepRow> Steps { get; set; } = [];
}

internal sealed class CalculationLineRow
{
    public Guid Id { get; set; }

    public OfficeId OfficeId { get; set; }

    public Guid CalculationId { get; set; }

    public int Position { get; set; }

    public required string Kind { get; set; }

    public string? Description { get; set; }

    public Money Amount { get; set; }

    public bool? Inss { get; set; }

    public bool? Irrf { get; set; }

    public bool? Fgts { get; set; }
}

// Passos sem arredondamento: as colunas não limitam as casas.
internal sealed class CalculationStepRow
{
    public Guid Id { get; set; }

    public OfficeId OfficeId { get; set; }

    public Guid CalculationId { get; set; }

    public int Position { get; set; }

    public required string Tax { get; set; }

    public required string Kind { get; set; }

    public decimal Base { get; set; }

    public decimal? Rate { get; set; }

    public decimal Value { get; set; }

    public int? Quantity { get; set; }
}

/// <summary>Marcou ou desmarcou a conferência; vale a última linha de cada cálculo.</summary>
internal sealed class CalculationCheckRow
{
    /// <summary>Gerado pelo banco: dá a ordem das marcas.</summary>
    public long Id { get; set; }

    public OfficeId OfficeId { get; set; }

    public Guid CalculationId { get; set; }

    public bool Checked { get; set; }

    public Guid AuthorId { get; set; }

    public DateTimeOffset AtUtc { get; set; }
}
