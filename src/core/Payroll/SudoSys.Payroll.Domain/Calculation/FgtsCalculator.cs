using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

public static class FgtsCalculator
{
    public static Result<TaxResult> Calculate(
        Competencia competencia, Money salary, IEnumerable<FgtsTable> tables, RoundingPolicy rounding)
    {
        if (salary < Money.Zero)
        {
            return Result.Failure<TaxResult>(PayrollErrors.SalaryNegative);
        }

        var selected = EffectiveTables.Select(tables, competencia, "fgts");
        if (selected.IsFailure)
        {
            return Result.Failure<TaxResult>(selected.Error);
        }

        var table = selected.Value;
        var total = rounding.Apply(salary * table.Rate);
        return Result.Success(new TaxResult(
            total,
            [new CalculationStep(StepKind.FgtsTotal, salary, table.Rate, total)],
            table.EffectiveFrom,
            table.Source));
    }
}
