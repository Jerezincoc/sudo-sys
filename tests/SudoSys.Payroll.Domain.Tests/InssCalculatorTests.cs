using SudoSys.Payroll.Domain.Calculation;
using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tests;

public class InssCalculatorTests
{
    private static readonly InssTable[] Tables = [OfficialTables.Inss2026, OfficialTables.Inss2025];

    // Golden (OD-008). Fonte 2026: Portaria MPS/MF nº 13/2026; 2025: Portaria MPS/MF nº 6/2025.
    // Os casos de 2800, 4500, 6000 e 8500 também constam do legado (v1.0-legacy, CalculoFolha.test.ts)
    // e foram recalculados faixa a faixa.
    [Theory]
    [InlineData(2026, 1, "1621.00", "121.58")]
    [InlineData(2026, 1, "2800.00", "227.69")]
    [InlineData(2026, 1, "4500.00", "431.51")]
    [InlineData(2026, 1, "6000.00", "641.51")]
    [InlineData(2026, 12, "8475.55", "988.09")]
    [InlineData(2026, 1, "8500.00", "988.09")]
    [InlineData(2026, 1, "30000.00", "988.09")]
    [InlineData(2025, 1, "1518.00", "113.85")]
    [InlineData(2025, 12, "6000.00", "649.60")]
    [InlineData(2025, 12, "9000.00", "951.63")]
    [InlineData(2026, 1, "0.00", "0.00")]
    public void CalculaProgressivoPorFaixasComTeto(int year, int month, string salary, string expected)
    {
        var result = Calculate(year, month, salary);

        Assert.Equal(Amount(expected), result.Value.Total);
    }

    [Fact]
    public void MemoriaMostraCadaFaixaSemArredondarEOTotalArredondado()
    {
        var result = Calculate(2026, 1, "2800.00").Value;

        Assert.Equal(
            [
                new CalculationStep(StepKind.InssBand, new Money(1621.00m), 0.075m, new Money(121.575m)),
                new CalculationStep(StepKind.InssBand, new Money(1179.00m), 0.09m, new Money(106.11m)),
                new CalculationStep(StepKind.InssTotal, new Money(2800.00m), null, new Money(227.69m)),
            ],
            result.Steps);
        Assert.Equal(OfficialTables.Month(2026, 1), result.TableEffectiveFrom);
        Assert.Equal(OfficialTables.Inss2026.Source, result.TableSource);
    }

    [Fact]
    public void FalhaQuandoNaoHaTabelaVigente()
    {
        var result = Calculate(2024, 12, "3000.00");

        Assert.Equal("payroll.inss_table_not_found", result.Error.Code);
    }

    [Fact]
    public void FalhaQuandoDuasTabelasComecamNaMesmaCompetencia()
    {
        var result = InssCalculator.Calculate(
            OfficialTables.Month(2026, 1),
            new Money(3000m),
            [OfficialTables.Inss2026, OfficialTables.Inss2026],
            RoundingPolicy.Provisional);

        Assert.Equal("payroll.inss_table_ambiguous", result.Error.Code);
    }

    [Fact]
    public void RecusaSalarioNegativo()
    {
        var result = Calculate(2026, 1, "-0.01");

        Assert.Equal("payroll.salary_negative", result.Error.Code);
    }

    [Theory]
    [InlineData("2000", "0.075", "1000", "0.09")]
    [InlineData("1000", "0.075", "2000", "1.5")]
    [InlineData("0", "0.075", "2000", "0.09")]
    public void RecusaTabelaInconsistente(string upTo1, string rate1, string upTo2, string rate2)
    {
        Assert.ThrowsAny<ArgumentException>(() => new InssTable(
            OfficialTables.Month(2026, 1),
            "teste",
            [new InssBand(Amount(upTo1), Decimal(rate1)), new InssBand(Amount(upTo2), Decimal(rate2))]));
    }

    [Fact]
    public void RecusaTabelaSemFaixas() => Assert.Throws<ArgumentException>(
        () => new InssTable(OfficialTables.Month(2026, 1), "teste", []));

    private static Result<TaxResult> Calculate(int year, int month, string salary) => InssCalculator.Calculate(
        OfficialTables.Month(year, month), Amount(salary), Tables, RoundingPolicy.Provisional);

    private static decimal Decimal(string text) =>
        decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static Money Amount(string text) => new(Decimal(text));
}
