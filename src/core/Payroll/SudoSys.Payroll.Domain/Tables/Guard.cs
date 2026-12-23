using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tables;

internal static class Guard
{
    public static void Rate(decimal rate)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rate);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rate, 1m);
    }

    /// <summary>Limites positivos e estritamente crescentes.</summary>
    public static void AscendingLimits(IEnumerable<Money> limits)
    {
        var previous = Money.Zero;
        foreach (var limit in limits)
        {
            if (limit <= previous)
            {
                throw new ArgumentException("Band limits must be positive and strictly ascending.", nameof(limits));
            }

            previous = limit;
        }
    }
}
