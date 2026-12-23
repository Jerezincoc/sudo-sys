using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tables;

/// <summary>Faixa da tabela progressiva; <see cref="UpTo"/> nulo só na última.</summary>
public sealed record IrrfBand(Money? UpTo, decimal Rate, Money Deduction);

/// <summary>
/// Redução do imposto apurado (Lei 15.270/2025): até <see cref="MaxReduction"/> para rendimentos até
/// <see cref="FullReductionUpTo"/>; daí até <see cref="PhaseOutUpTo"/>,
/// <see cref="Intercept"/> − <see cref="Slope"/> × rendimentos.
/// </summary>
public sealed record IrrfReduction(
    Money FullReductionUpTo, Money MaxReduction, Money PhaseOutUpTo, Money Intercept, decimal Slope);

public sealed class IrrfTable : IEffectiveDated
{
    public IrrfTable(
        Competencia effectiveFrom,
        string source,
        IEnumerable<IrrfBand> bands,
        Money dependentDeduction,
        Money simplifiedDiscount,
        Money withholdingWaiverLimit,
        IrrfReduction? reduction)
    {
        ArgumentNullException.ThrowIfNull(effectiveFrom);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        Bands = [.. bands];
        if (Bands is not [.., { UpTo: null }] || Bands.SkipLast(1).Any(band => band.UpTo is null))
        {
            throw new ArgumentException("Only the last band, and always the last, has no limit.", nameof(bands));
        }

        Guard.AscendingLimits(Bands.SkipLast(1).Select(band => band.UpTo!.Value));
        foreach (var band in Bands)
        {
            Guard.Rate(band.Rate);
            Guard.NotNegative(band.Deduction.Amount);
        }

        Guard.NotNegative(dependentDeduction.Amount, simplifiedDiscount.Amount, withholdingWaiverLimit.Amount);
        if (reduction is not null)
        {
            Guard.NotNegative(
                reduction.FullReductionUpTo.Amount,
                reduction.MaxReduction.Amount,
                reduction.PhaseOutUpTo.Amount,
                reduction.Intercept.Amount,
                reduction.Slope);
            if (reduction.PhaseOutUpTo < reduction.FullReductionUpTo)
            {
                throw new ArgumentException("The reduction cannot end before its full range.", nameof(reduction));
            }
        }

        EffectiveFrom = effectiveFrom;
        Source = source;
        DependentDeduction = dependentDeduction;
        SimplifiedDiscount = simplifiedDiscount;
        WithholdingWaiverLimit = withholdingWaiverLimit;
        Reduction = reduction;
    }

    public Competencia EffectiveFrom { get; }

    public string Source { get; }

    public IReadOnlyList<IrrfBand> Bands { get; }

    public Money DependentDeduction { get; }

    public Money SimplifiedDiscount { get; }

    /// <summary>Imposto até este valor não é retido.</summary>
    public Money WithholdingWaiverLimit { get; }

    public IrrfReduction? Reduction { get; }
}
