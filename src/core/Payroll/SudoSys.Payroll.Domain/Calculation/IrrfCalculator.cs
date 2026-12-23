using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

/// <summary>IRRF mensal sobre um salário; a tabela é a do mês de pagamento.</summary>
public static class IrrfCalculator
{
    public static Result<IrrfResult> Calculate(
        Competencia paymentMonth,
        Money gross,
        Money inss,
        int dependents,
        IEnumerable<IrrfTable> tables,
        RoundingPolicy rounding)
    {
        if (gross >= Money.Zero && inss > gross)
        {
            return Result.Failure<IrrfResult>(PayrollErrors.InssOutOfRange);
        }

        return FromSeparateBases(paymentMonth, gross, inss, dependents, tables, rounding);
    }

    /// <summary>
    /// Para o holerite, em que o INSS vem de outra base e pode passar o rendimento de IRRF: a base
    /// de cálculo então zera.
    /// </summary>
    internal static Result<IrrfResult> FromSeparateBases(
        Competencia paymentMonth,
        Money gross,
        Money inss,
        int dependents,
        IEnumerable<IrrfTable> tables,
        RoundingPolicy rounding)
    {
        var invalid = gross < Money.Zero ? PayrollErrors.SalaryNegative
            : inss < Money.Zero ? PayrollErrors.InssOutOfRange
            : dependents < 0 ? PayrollErrors.DependentsNegative
            : null;
        if (invalid is not null)
        {
            return Result.Failure<IrrfResult>(invalid);
        }

        var selected = EffectiveTables.Select(tables, paymentMonth, "irrf");
        if (selected.IsFailure)
        {
            return Result.Failure<IrrfResult>(selected.Error);
        }

        var table = selected.Value;
        var steps = new List<CalculationStep>();

        var forDependents = table.DependentDeduction * dependents;
        if (dependents > 0)
        {
            steps.Add(new CalculationStep(StepKind.IrrfDependents, table.DependentDeduction, null, forDependents)
            {
                Quantity = dependents,
            });
        }

        var legal = inss + forDependents;
        steps.Add(new CalculationStep(StepKind.IrrfLegalDeductions, inss, null, legal));

        // O imposto não cresce quando a base diminui: a maior dedução é a mais favorável.
        var simplified = table.SimplifiedDiscount > legal;
        if (simplified)
        {
            steps.Add(new CalculationStep(StepKind.IrrfSimplifiedDiscount, gross, null, table.SimplifiedDiscount));
        }

        var taxableBase = NotNegative(gross - (simplified ? table.SimplifiedDiscount : legal));
        steps.Add(new CalculationStep(StepKind.IrrfTaxableBase, gross, null, taxableBase));

        var band = table.Bands.First(candidate => candidate.UpTo is not { } upTo || taxableBase <= upTo);
        var bandTax = taxableBase * band.Rate;
        steps.Add(new CalculationStep(StepKind.IrrfBandTax, taxableBase, band.Rate, bandTax));
        steps.Add(new CalculationStep(StepKind.IrrfBandDeduction, taxableBase, null, band.Deduction));

        var tax = NotNegative(bandTax - band.Deduction);
        var reduction = Reduction(table.Reduction, gross, tax);
        if (reduction > Money.Zero)
        {
            steps.Add(new CalculationStep(StepKind.IrrfReduction, gross, null, reduction));
        }

        // PONTO A CONFIRMAR: com mais de um pagamento no mês, o limite vale para a soma.
        var total = rounding.Apply(tax - reduction);
        if (total > Money.Zero && total <= table.WithholdingWaiverLimit)
        {
            steps.Add(new CalculationStep(StepKind.IrrfWithholdingWaiver, total, null, total));
            total = Money.Zero;
        }

        steps.Add(new CalculationStep(StepKind.IrrfTotal, taxableBase, null, total));
        return Result.Success(new IrrfResult(
            new TaxResult(total, steps, table.EffectiveFrom, table.Source), simplified));
    }

    // PONTO A CONFIRMAR: a redução usa o rendimento bruto tributável (exemplos da Receita), não a
    // base já líquida das deduções.
    private static Money Reduction(IrrfReduction? rule, Money gross, Money tax)
    {
        if (rule is null || gross > rule.PhaseOutUpTo)
        {
            return Money.Zero;
        }

        var limit = gross <= rule.FullReductionUpTo
            ? rule.MaxReduction
            : NotNegative(rule.Intercept - (gross * rule.Slope));
        return limit < tax ? limit : tax;
    }

    private static Money NotNegative(Money money) => money < Money.Zero ? Money.Zero : money;
}
