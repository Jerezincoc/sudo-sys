using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tables;

public sealed record InssBand(Money UpTo, decimal Rate);

/// <summary>Contribuição do empregado: progressiva por faixas; o limite da última é o teto.</summary>
public sealed class InssTable : IEffectiveDated
{
    public InssTable(Competencia effectiveFrom, string source, IEnumerable<InssBand> bands)
    {
        ArgumentNullException.ThrowIfNull(effectiveFrom);
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        Bands = [.. bands];
        if (Bands.Count == 0)
        {
            throw new ArgumentException("A table needs at least one band.", nameof(bands));
        }

        Guard.AscendingLimits(Bands.Select(band => band.UpTo));
        foreach (var band in Bands)
        {
            Guard.Rate(band.Rate);
        }

        EffectiveFrom = effectiveFrom;
        Source = source;
    }

    public Competencia EffectiveFrom { get; }

    public string Source { get; }

    public IReadOnlyList<InssBand> Bands { get; }
}
