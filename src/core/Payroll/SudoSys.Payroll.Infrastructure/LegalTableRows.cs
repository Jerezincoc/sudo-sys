namespace SudoSys.Payroll.Infrastructure;

// Linhas do banco; o cálculo só vê as tabelas do domínio, que validam os valores ao serem criadas.
internal abstract class TableRow
{
    public DateOnly EffectiveFrom { get; set; }

    public required string Source { get; set; }

    public bool OfficiallyVerified { get; set; }
}

internal sealed class InssTableRow : TableRow
{
    public List<InssBandRow> Bands { get; set; } = [];
}

internal sealed class InssBandRow
{
    public DateOnly EffectiveFrom { get; set; }

    public decimal UpTo { get; set; }

    public decimal Rate { get; set; }
}

internal sealed class IrrfTableRow : TableRow
{
    public decimal DependentDeduction { get; set; }

    public decimal SimplifiedDiscount { get; set; }

    public decimal WithholdingWaiverLimit { get; set; }

    public decimal? ReductionFullUpTo { get; set; }

    public decimal? ReductionMax { get; set; }

    public decimal? ReductionPhaseOutUpTo { get; set; }

    public decimal? ReductionIntercept { get; set; }

    public decimal? ReductionSlope { get; set; }

    public List<IrrfBandRow> Bands { get; set; } = [];
}

internal sealed class IrrfBandRow
{
    public DateOnly EffectiveFrom { get; set; }

    public int Position { get; set; }

    public decimal? UpTo { get; set; }

    public decimal Rate { get; set; }

    public decimal Deduction { get; set; }
}

internal sealed class FgtsTableRow : TableRow
{
    public decimal Rate { get; set; }
}
