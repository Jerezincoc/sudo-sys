using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

public static class InssCalculator
{
    public static Result<TaxResult> Calculate(
        Competencia competencia, Money salary, IEnumerable<InssTable> tables, RoundingPolicy rounding)
    {
        if (salary < Money.Zero)
        {
            return Result.Failure<TaxResult>(PayrollErrors.SalaryNegative);
        }

        var selected = EffectiveTables.Select(tables, competencia, "inss");
        if (selected.IsFailure)
        {
            return Result.Failure<TaxResult>(selected.Error);
        }

        var table = selected.Value;
        var steps = new List<CalculationStep>();
        var total = Money.Zero;
        var floor = Money.Zero;
        foreach (var band in table.Bands.TakeWhile(_ => salary > floor))
        {
            var portion = (salary < band.UpTo ? salary : band.UpTo) - floor;
            var value = portion * band.Rate;
            steps.Add(new CalculationStep(StepKind.InssBand, portion, band.Rate, value));
            total += value;
            floor = band.UpTo;
        }

        total = rounding.Apply(total);
        steps.Add(new CalculationStep(StepKind.InssTotal, salary, null, total));
        return Result.Success(new TaxResult(total, steps, table.EffectiveFrom, table.Source));
    }
}
