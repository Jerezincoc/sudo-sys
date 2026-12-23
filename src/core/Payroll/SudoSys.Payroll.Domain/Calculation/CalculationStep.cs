using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

/// <summary>Identifica o passo sem texto fixo; quem apresenta traduz (OD-025).</summary>
public enum StepKind
{
    InssBand,
    InssTotal,
    IrrfDependents,
    IrrfLegalDeductions,
    IrrfSimplifiedDiscount,
    IrrfTaxableBase,
    IrrfBandTax,
    IrrfBandDeduction,
    IrrfReduction,
    IrrfWithholdingWaiver,
    IrrfTotal,
    FgtsTotal,
}

/// <summary>Um passo da memória de cálculo (OD-020).</summary>
public sealed record CalculationStep(StepKind Kind, Money Base, decimal? Rate, Money Value)
{
    /// <summary>Unidades multiplicadas, quando o valor não vem de uma alíquota (ex.: dependentes).</summary>
    public int? Quantity { get; init; }
}
