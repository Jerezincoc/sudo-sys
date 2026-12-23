using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

/// <summary>Parcela de uma base, com sinal. <see cref="Entry"/> nulo é o salário.</summary>
public sealed record BaseComponent(PayslipEntry? Entry, Money Amount);

/// <summary>Base de um tributo e sua composição (OD-020).</summary>
public sealed record TaxBase(Money Total, IReadOnlyList<BaseComponent> Components)
{
    internal static TaxBase Compose(
        Money salary, IReadOnlyList<PayslipEntry> entries, Func<PayslipEntry, bool> affects)
    {
        List<BaseComponent> components =
        [
            new(null, salary),
            .. entries.Where(affects).Select(entry => new BaseComponent(
                entry, entry.Type == EntryType.Earning ? entry.Amount : Money.Zero - entry.Amount)),
        ];
        return new TaxBase(components.Aggregate(Money.Zero, (sum, part) => sum + part.Amount), components);
    }
}

/// <summary>Cada tributo tem a sua base: a incidência de um lançamento varia entre eles.</summary>
public sealed record TaxBases(TaxBase Inss, TaxBase Irrf, TaxBase Fgts);
