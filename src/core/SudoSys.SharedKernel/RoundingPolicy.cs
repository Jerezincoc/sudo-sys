namespace SudoSys.SharedKernel;

/// <summary>Política central de arredondamento de dinheiro (OD-014).</summary>
public sealed record RoundingPolicy
{
    public RoundingPolicy(int decimals, MidpointRounding mode)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(decimals);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(decimals, 28);
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown rounding mode.");
        }

        Decimals = decimals;
        Mode = mode;
    }

    /// <summary>
    /// PROVISÓRIO, a confirmar por Jeremias: o modo e o momento do arredondamento são regra
    /// trabalhista e não foram decididos.
    /// </summary>
    public static RoundingPolicy Provisional { get; } = new(2, MidpointRounding.AwayFromZero);

    public int Decimals { get; }

    public MidpointRounding Mode { get; }

    public Money Apply(Money money) => new(Math.Round(money.Amount, Decimals, Mode));
}
