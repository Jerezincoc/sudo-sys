using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

/// <summary>Identifica o passo sem texto fixo; quem apresenta traduz (OD-025).</summary>
public enum StepKind
{
    InssBand,
    InssTotal,
}

/// <summary>Um passo da memória de cálculo (OD-020).</summary>
public sealed record CalculationStep(StepKind Kind, Money Base, decimal? Rate, Money Value);
