using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

public static class PayslipCalculator
{
    /// <summary>
    /// Sobe quando uma mudança no código puder alterar um resultado: o que foi calculado pela versão
    /// anterior passa a desatualizado.
    /// </summary>
    public const string EngineVersion = "1";

    /// <summary>Holerite só do salário, sem lançamentos avulsos.</summary>
    public static Result<Payslip> Calculate(
        Competencia competencia,
        Competencia paymentMonth,
        Money salary,
        int dependents,
        PayrollTables tables,
        RoundingPolicy rounding) =>
        Calculate(competencia, paymentMonth, salary, [], dependents, tables, rounding);

    /// <summary>
    /// INSS e FGTS usam a tabela da <paramref name="competencia"/>; o IRRF, a do
    /// <paramref name="paymentMonth"/> (IN RFB nº 1.500/2014, art. 58).
    /// </summary>
    public static Result<Payslip> Calculate(
        Competencia competencia,
        Competencia paymentMonth,
        Money salary,
        IReadOnlyList<PayslipEntry> entries,
        int dependents,
        PayrollTables tables,
        RoundingPolicy rounding)
    {
        // Entrada com fração de centavo faria o líquido sair com mais casas que os tributos.
        if (rounding.Apply(salary) != salary)
        {
            return Result.Failure<Payslip>(PayrollErrors.SalaryPrecision);
        }

        var invalid = salary < Money.Zero
            ? PayrollErrors.SalaryNegative
            : entries.Select(entry => Validate(entry, rounding)).FirstOrDefault(error => error is not null);
        if (invalid is not null)
        {
            return Result.Failure<Payslip>(invalid);
        }

        var bases = new TaxBases(
            TaxBase.Compose(salary, entries, entry => entry.AffectsInss),
            TaxBase.Compose(salary, entries, entry => entry.AffectsIrrf),
            TaxBase.Compose(salary, entries, entry => entry.AffectsFgts));

        // Zerar em silêncio esconderia um lançamento errado.
        var negative = bases.Inss.Total < Money.Zero ? PayrollErrors.InssBaseNegative
            : bases.Irrf.Total < Money.Zero ? PayrollErrors.IrrfBaseNegative
            : bases.Fgts.Total < Money.Zero ? PayrollErrors.FgtsBaseNegative
            : null;
        if (negative is not null)
        {
            return Result.Failure<Payslip>(negative);
        }

        var inss = InssCalculator.Calculate(competencia, bases.Inss.Total, tables.Inss, rounding);
        if (inss.IsFailure)
        {
            return Result.Failure<Payslip>(inss.Error);
        }

        var irrf = IrrfCalculator.FromSeparateBases(
            paymentMonth, bases.Irrf.Total, inss.Value.Total, dependents, tables.Irrf, rounding);
        if (irrf.IsFailure)
        {
            return Result.Failure<Payslip>(irrf.Error);
        }

        var fgts = FgtsCalculator.Calculate(competencia, bases.Fgts.Total, tables.Fgts, rounding);
        return fgts.IsSuccess
            ? Result.Success(new Payslip(
                competencia, paymentMonth, salary, entries, bases, inss.Value, irrf.Value, fgts.Value))
            : Result.Failure<Payslip>(fgts.Error);
    }

    private static Error? Validate(PayslipEntry entry, RoundingPolicy rounding) =>
        string.IsNullOrWhiteSpace(entry.Description) ? PayrollErrors.EntryDescriptionRequired
        : !Enum.IsDefined(entry.Type) ? PayrollErrors.EntryTypeInvalid
        : entry.Amount <= Money.Zero ? PayrollErrors.EntryAmountNotPositive
        : rounding.Apply(entry.Amount) != entry.Amount ? PayrollErrors.EntryPrecision
        : null;
}
