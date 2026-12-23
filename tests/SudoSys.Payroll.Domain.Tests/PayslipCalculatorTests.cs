using System.Globalization;
using SudoSys.Payroll.Domain.Calculation;
using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tests;

public class PayslipCalculatorTests
{
    // Golden (OD-008). FGTS: Lei nº 8.036/1990, art. 15. INSS: Portarias MPS/MF nº 6/2025 e
    // nº 13/2026. IRRF: Leis nº 15.191/2025 e 15.270/2025.
    [Theory]
    [InlineData(2026, 1, "2800.00", 0, "227.69", "0.00", "224.00", "2572.31")]
    [InlineData(2026, 1, "6000.00", 0, "641.51", "385.10", "480.00", "4973.39")]
    [InlineData(2026, 1, "8500.00", 2, "988.09", "1052.77", "680.00", "6459.14")]
    [InlineData(2025, 12, "6000.00", 0, "649.60", "562.63", "480.00", "4787.77")]
    [InlineData(2026, 1, "1621.07", 0, "121.58", "0.00", "129.69", "1499.49")]
    public void CalculaOHolerite(
        int year, int month, string gross, int dependents, string inss, string irrf, string fgts, string net)
    {
        var payslip = Calculate(year, month, gross, dependents).Value;

        Assert.Equal(
            (Amount(gross), Amount(inss), Amount(irrf), Amount(fgts), Amount(net)),
            (payslip.Gross, payslip.Inss.Total, payslip.Irrf.Total, payslip.Fgts.Total, payslip.Net));
    }

    [Fact]
    public void FgtsEEncargoENaoDescontaDoLiquido()
    {
        var payslip = Calculate(2026, 1, "6000.00", 0).Value;

        Assert.Equal(payslip.Gross - payslip.Inss.Total - payslip.Irrf.Total, payslip.Net);
        Assert.Equal(
            [
                new CalculationStep(StepKind.FgtsTotal, new Money(6000.00m), 0.08m, new Money(480.00m)),
            ],
            payslip.Fgts.Steps);
    }

    [Theory]
    [InlineData(2025, 4, "payroll.irrf_table_not_found")]
    [InlineData(2024, 1, "payroll.inss_table_not_found")]
    public void FalhaInteiroQuandoFaltaUmaTabela(int year, int month, string code)
    {
        var result = Calculate(year, month, "3000.00", 0);

        Assert.Equal(code, result.Error.Code);
    }

    [Fact]
    public void FalhaQuandoFaltaATabelaDeFgts()
    {
        var tables = new PayrollTables([OfficialTables.Inss2026], [OfficialTables.Irrf2026], []);

        var result = PayslipCalculator.Calculate(
            OfficialTables.Month(2026, 1), new Money(3000m), 0, tables, RoundingPolicy.Provisional);

        Assert.Equal("payroll.fgts_table_not_found", result.Error.Code);
    }

    [Fact]
    public void RecusaSalarioComFracaoDeCentavo()
    {
        var result = Calculate(2026, 1, "3000.001", 0);

        Assert.Equal("payroll.salary_precision", result.Error.Code);
    }

    private static Result<Payslip> Calculate(int year, int month, string gross, int dependents) =>
        PayslipCalculator.Calculate(
            OfficialTables.Month(year, month),
            Amount(gross),
            dependents,
            OfficialTables.All,
            RoundingPolicy.Provisional);

    private static Money Amount(string text) => new(decimal.Parse(text, CultureInfo.InvariantCulture));
}
