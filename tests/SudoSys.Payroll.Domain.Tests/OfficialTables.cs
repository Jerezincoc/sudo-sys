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

    public static Competencia Month(int year, int month) => Competencia.Create(year, month).Value;

    private static InssBand Inss(decimal upTo, decimal rate) => new(new Money(upTo), rate);
}
