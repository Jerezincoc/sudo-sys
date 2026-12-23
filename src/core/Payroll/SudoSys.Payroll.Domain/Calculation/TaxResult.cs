using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

/// <summary>Total arredondado, a memória que o explica e a tabela usada.</summary>
public sealed record TaxResult(
    Money Total,
    IReadOnlyList<CalculationStep> Steps,
    Competencia TableEffectiveFrom,
    string TableSource);
