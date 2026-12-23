using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tests;

/// <summary>
/// Dados de teste. Valores conferidos por resumo de página; a conferência no texto oficial por uma
/// pessoa está pendente (docs/proposals/PROP-004-calculo-mensal.md).
/// </summary>
internal static class OfficialTables
{
    public static InssTable Inss2025 { get; } = new(
        Month(2025, 1),
        "Portaria Interministerial MPS/MF nº 6, de 10/1/2025",
        [Inss(1518.00m, 0.075m), Inss(2793.88m, 0.09m), Inss(4190.83m, 0.12m), Inss(8157.41m, 0.14m)]);

    public static InssTable Inss2026 { get; } = new(
        Month(2026, 1),
        "Portaria Interministerial MPS/MF nº 13, de 9/1/2026",
        [Inss(1621.00m, 0.075m), Inss(2902.84m, 0.09m), Inss(4354.27m, 0.12m), Inss(8475.55m, 0.14m)]);

    /// <summary>Faixas da Lei 15.191/2025, pagamentos a partir de maio/2025.</summary>
    public static IrrfTable Irrf2025 { get; } = Irrf(Month(2025, 5), "Lei nº 15.191/2025", reduction: null);

    /// <summary>Mesmas faixas, com a redução da Lei 15.270/2025 a partir de 2026.</summary>
    public static IrrfTable Irrf2026 { get; } = Irrf(
        Month(2026, 1),
        "Leis nº 15.191/2025 e 15.270/2025",
        new IrrfReduction(new Money(5000.00m), new Money(312.89m), new Money(7350.00m), new Money(978.62m), 0.133145m));

    public static FgtsTable Fgts { get; } = new(Month(1990, 5), "Lei nº 8.036/1990, art. 15", 0.08m);

    public static PayrollTables All { get; } = new([Inss2025, Inss2026], [Irrf2025, Irrf2026], [Fgts]);

    public static Competencia Month(int year, int month) => Competencia.Create(year, month).Value;

    private static IrrfTable Irrf(Competencia from, string source, IrrfReduction? reduction) => new(
        from,
        source,
        [
            new IrrfBand(new Money(2428.80m), 0m, Money.Zero),
            new IrrfBand(new Money(2826.65m), 0.075m, new Money(182.16m)),
            new IrrfBand(new Money(3751.05m), 0.15m, new Money(394.16m)),
            new IrrfBand(new Money(4664.68m), 0.225m, new Money(675.49m)),
            new IrrfBand(null, 0.275m, new Money(908.73m)),
        ],
        dependentDeduction: new Money(189.59m),
        simplifiedDiscount: new Money(607.20m),
        withholdingWaiverLimit: new Money(10.00m), // Lei nº 9.430/1996, art. 67
        reduction);

    private static InssBand Inss(decimal upTo, decimal rate) => new(new Money(upTo), rate);
}
