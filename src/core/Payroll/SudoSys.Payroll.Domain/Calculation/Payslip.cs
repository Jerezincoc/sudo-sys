using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Calculation;

/// <summary>Holerite de um salário mensal. O FGTS é encargo e não entra no líquido.</summary>
public sealed record Payslip(
    Competencia Competencia,
    Competencia PaymentMonth,
    Money Gross,
    TaxResult Inss,
    IrrfResult Irrf,
    TaxResult Fgts)
{
    public Money Net => Gross - Inss.Total - Irrf.Total;
}
