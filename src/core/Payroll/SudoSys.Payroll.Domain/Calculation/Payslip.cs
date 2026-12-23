using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

/// <summary>Holerite mensal: salário e lançamentos avulsos. O FGTS é encargo e não entra no líquido.</summary>
public sealed record Payslip(
    Competencia Competencia,
    Competencia PaymentMonth,
    Money Salary,
    IReadOnlyList<PayslipEntry> Entries,
    TaxBases Bases,
    TaxResult Inss,
    IrrfResult Irrf,
    TaxResult Fgts)
{
    /// <summary>Salário e proventos avulsos.</summary>
    public Money Gross => Salary + Sum(EntryType.Earning);

    /// <summary>Descontos avulsos; INSS e IRRF não entram.</summary>
    public Money Discounts => Sum(EntryType.Discount);

    public Money Net => Gross - Discounts - Inss.Total - Irrf.Total;

    /// <summary>Permitido, mas quem apresenta deve alertar.</summary>
    public bool HasNegativeNet => Net < Money.Zero;

    private Money Sum(EntryType type) => Entries
        .Where(entry => entry.Type == type)
        .Aggregate(Money.Zero, (sum, entry) => sum + entry.Amount);
}
