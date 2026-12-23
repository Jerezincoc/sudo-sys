using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tables;

/// <summary>Encargo do empregador sobre a remuneração; não é descontado do empregado.</summary>
public sealed class FgtsTable : IEffectiveDated
{
    public FgtsTable(Competencia effectiveFrom, string source, decimal rate)
    {
        ArgumentNullException.ThrowIfNull(effectiveFrom);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        Guard.Rate(rate);
        EffectiveFrom = effectiveFrom;
        Source = source;
        Rate = rate;
    }

    public Competencia EffectiveFrom { get; }

    public string Source { get; }

    public decimal Rate { get; }
}
