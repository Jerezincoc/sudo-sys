using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

public sealed record IrrfResult(TaxResult Tax, bool UsedSimplifiedDiscount)
{
    public Money Total => Tax.Total;

    public IReadOnlyList<CalculationStep> Steps => Tax.Steps;
}
