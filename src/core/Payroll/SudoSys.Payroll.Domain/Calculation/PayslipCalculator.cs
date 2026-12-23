using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

public static class PayslipCalculator
{
    public static Result<Payslip> Calculate(
        Competencia competencia, Money gross, int dependents, PayrollTables tables, RoundingPolicy rounding)
    {
        // Entrada com fração de centavo faria o líquido sair com mais casas que os tributos.
        if (rounding.Apply(gross) != gross)
        {
            return Result.Failure<Payslip>(PayrollErrors.SalaryPrecision);
        }

        var inss = InssCalculator.Calculate(competencia, gross, tables.Inss, rounding);
        if (inss.IsFailure)
        {
            return Result.Failure<Payslip>(inss.Error);
        }

        var irrf = IrrfCalculator.Calculate(competencia, gross, inss.Value.Total, dependents, tables.Irrf, rounding);
        if (irrf.IsFailure)
        {
            return Result.Failure<Payslip>(irrf.Error);
        }

        var fgts = FgtsCalculator.Calculate(competencia, gross, tables.Fgts, rounding);
        return fgts.IsSuccess
            ? Result.Success(new Payslip(competencia, gross, inss.Value, irrf.Value, fgts.Value))
            : Result.Failure<Payslip>(fgts.Error);
    }
}
