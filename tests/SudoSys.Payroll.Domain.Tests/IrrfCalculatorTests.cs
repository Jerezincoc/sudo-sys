using System.Globalization;
using SudoSys.Payroll.Domain.Calculation;
using SudoSys.Payroll.Domain.Tables;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tests;

public class IrrfCalculatorTests
{
    private static readonly IrrfTable[] Tables = [OfficialTables.Irrf2025, OfficialTables.Irrf2026];

    // Golden (OD-008). Faixas, dependente e desconto simplificado: Lei nº 15.191/2025
    // (gov.br/receitafederal, tabelas 2026). Redução: Lei nº 15.270/2025. O INSS de entrada é o
    // das Portarias MPS/MF nº 6/2025 e nº 13/2026. Bruto 2800, 4500, 6000 e 8500 constam do
    // legado (v1.0-legacy, CalculoFolha.test.ts) e foram recalculados.
    [Theory]
    // isento pela própria faixa
    [InlineData(2026, 1, "2800.00", "227.69", 0, "0.00")]
    // redução zera o imposto
    [InlineData(2026, 1, "4500.00", "431.51", 0, "0.00")]
    [InlineData(2026, 1, "0.00", "0.00", 0, "0.00")]
    [InlineData(2026, 1, "5100.00", "515.51", 0, "35.81")]
    [InlineData(2026, 1, "6000.00", "641.51", 1, "332.97")]
    [InlineData(2026, 1, "5000.00", "501.51", 0, "0.00")]
    [InlineData(2026, 1, "5000.01", "501.52", 0, "0.00")]
    // redução parcial
    [InlineData(2026, 1, "6000.00", "641.51", 0, "385.10")]
    [InlineData(2026, 1, "7350.00", "830.51", 0, "884.13")]
    // acima do limite da redução
    [InlineData(2026, 1, "7350.01", "830.52", 0, "884.13")]
    [InlineData(2026, 1, "8500.00", "988.09", 2, "1052.77")]
    // 2025: sem redução
    [InlineData(2025, 12, "6000.00", "649.60", 0, "562.63")]
    [InlineData(2025, 5, "2800.00", "229.41", 0, "0.00")]
    [InlineData(2025, 12, "4000.00", "373.41", 0, "114.76")]
    public void CalculaOImpostoMensal(
        int year, int month, string gross, string inss, int dependents, string expected)
    {
        var result = Calculate(year, month, gross, inss, dependents);

        Assert.Equal(Amount(expected), result.Value.Total);
    }

    // Dispensa de retenção: Lei nº 9.430/1996, art. 67; IN RFB nº 1.500/2014, art. 61.
    [Theory]
    [InlineData(2026, "5020.00", "504.31", "0.00")] // 7,16 apurados
    [InlineData(2025, "3169.33", "0.00", "0.00")] // exatamente 10,00
    [InlineData(2025, "3169.47", "0.00", "10.01")]
    public void DispensaARetencaoAteOLimiteDaTabela(int year, string gross, string inss, string expected)
    {
        var result = Calculate(year, 12, gross, inss, 0);

        Assert.Equal(Amount(expected), result.Value.Total);
    }

    [Fact]
    public void MemoriaMostraADispensa()
    {
        var steps = Calculate(2026, 1, "5020.00", "504.31", 0).Value.Steps;

        Assert.Equal(
            [
                Step(StepKind.IrrfWithholdingWaiver, "7.16", null, "7.16"),
                Step(StepKind.IrrfTotal, "4412.80", null, "0.00"),
            ],
            steps.TakeLast(2));
    }

    [Fact]
    public void UsaODescontoSimplificadoQuandoForMaiorQueAsDeducoesLegais()
    {
        var result = Calculate(2026, 1, "4500.00", "431.51", 0).Value;

        Assert.Equal(
            [
                Step(StepKind.IrrfLegalDeductions, "431.51", null, "431.51"),
                Step(StepKind.IrrfSimplifiedDiscount, "4500.00", null, "607.20"),
                Step(StepKind.IrrfTaxableBase, "4500.00", null, "3892.80"),
                Step(StepKind.IrrfBandTax, "3892.80", "0.225", "875.880"),
                Step(StepKind.IrrfBandDeduction, "3892.80", null, "675.49"),
                Step(StepKind.IrrfReduction, "4500.00", null, "200.390"),
                Step(StepKind.IrrfTotal, "3892.80", null, "0.00"),
            ],
            result.Steps);
    }

    [Fact]
    public void UsaAsDeducoesLegaisComDependentesQuandoForemMaiores()
    {
        var result = Calculate(2026, 1, "8500.00", "988.09", 2).Value;

        Assert.Equal(
            [
                Step(StepKind.IrrfDependents, "189.59", null, "379.18") with { Quantity = 2 },
                Step(StepKind.IrrfLegalDeductions, "988.09", null, "1367.27"),
                Step(StepKind.IrrfTaxableBase, "8500.00", null, "7132.73"),
                Step(StepKind.IrrfBandTax, "7132.73", "0.275", "1961.50075"),
                Step(StepKind.IrrfBandDeduction, "7132.73", null, "908.73"),
                Step(StepKind.IrrfTotal, "7132.73", null, "1052.77"),
            ],
            result.Steps);
    }

    [Theory]
    [InlineData(2025, 4)]
    [InlineData(2025, 1)]
    public void FalhaSemTabelaVigente(int year, int month)
    {
        var result = Calculate(year, month, "3000.00", "253.41", 0);

        Assert.Equal("payroll.irrf_table_not_found", result.Error.Code);
    }

    [Theory]
    [InlineData("-1.00", "0.00", 0, "payroll.salary_negative")]
    [InlineData("1000.00", "-1.00", 0, "payroll.inss_out_of_range")]
    [InlineData("1000.00", "1000.01", 0, "payroll.inss_out_of_range")]
    [InlineData("1000.00", "75.00", -1, "payroll.dependents_negative")]
    public void RecusaEntradasInvalidas(string gross, string inss, int dependents, string code)
    {
        var result = Calculate(2026, 1, gross, inss, dependents);

        Assert.Equal(code, result.Error.Code);
    }

    [Fact]
    public void RecusaTabelaSemUltimaFaixaAberta() => Assert.Throws<ArgumentException>(() => new IrrfTable(
        OfficialTables.Month(2026, 1),
        "teste",
        [new IrrfBand(new Money(1000m), 0m, Money.Zero)],
        Money.Zero,
        Money.Zero,
        Money.Zero,
        null));

    // Bordas das faixas (Lei nº 15.191/2025), em 2025 para não haver redução. O salário é a base
    // mais o desconto simplificado de 607,20. Os totais até 10,00 caem na dispensa.
    [Theory]
    [InlineData("2428.79", "0", "0.00")]
    [InlineData("2428.80", "0", "0.00")]
    [InlineData("2428.81", "0.075", "0.00")]
    [InlineData("2826.64", "0.075", "29.84")]
    [InlineData("2826.65", "0.075", "29.84")]
    [InlineData("2826.66", "0.15", "29.84")]
    [InlineData("3751.04", "0.15", "168.50")]
    [InlineData("3751.05", "0.15", "168.50")]
    [InlineData("3751.06", "0.225", "168.50")]
    [InlineData("4664.67", "0.225", "374.06")]
    [InlineData("4664.68", "0.225", "374.06")]
    [InlineData("4664.69", "0.275", "374.06")]
    public void UsaAFaixaCertaNasBordas(string taxableBase, string rate, string expected)
    {
        var gross = (Decimal(taxableBase) + 607.20m).ToString(CultureInfo.InvariantCulture);

        var result = Calculate(2025, 12, gross, "0.00", 0).Value;

        var band = Assert.Single(result.Steps, step => step.Kind == StepKind.IrrfBandTax);
        Assert.Equal((Amount(taxableBase), Decimal(rate)), (band.Base, band.Rate));
        Assert.Equal(Amount(expected), result.Total);
    }

    [Theory]
    [InlineData("dependente")]
    [InlineData("simplificado")]
    [InlineData("dispensa")]
    [InlineData("parcela")]
    [InlineData("reducao-integral-ate")]
    [InlineData("reducao-maxima")]
    [InlineData("reducao-fim")]
    [InlineData("reducao-intercepto")]
    [InlineData("reducao-coeficiente")]
    [InlineData("reducao-limites-invertidos")]
    public void RecusaTabelaComValorInvalido(string invalid)
    {
        Money Value(string field, decimal valid) => new(invalid == field ? -0.01m : valid);
        var reduction = new IrrfReduction(
            Value("reducao-integral-ate", 5000m),
            Value("reducao-maxima", 312.89m),
            invalid == "reducao-limites-invertidos" ? new Money(4999.99m) : Value("reducao-fim", 7350m),
            Value("reducao-intercepto", 978.62m),
            invalid == "reducao-coeficiente" ? -0.1m : 0.133145m);

        Assert.ThrowsAny<ArgumentException>(() => new IrrfTable(
            OfficialTables.Month(2026, 1),
            "teste",
            [new IrrfBand(null, 0.1m, Value("parcela", 0m))],
            Value("dependente", 0m),
            Value("simplificado", 0m),
            Value("dispensa", 0m),
            reduction));
    }

    private static Result<IrrfResult> Calculate(int year, int month, string gross, string inss, int dependents) =>
        IrrfCalculator.Calculate(
            OfficialTables.Month(year, month),
            Amount(gross),
            Amount(inss),
            dependents,
            Tables,
            RoundingPolicy.Provisional);

    private static CalculationStep Step(StepKind kind, string @base, string? rate, string value) =>
        new(kind, Amount(@base), rate is null ? null : Decimal(rate), Amount(value));

    private static decimal Decimal(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    private static Money Amount(string text) => new(Decimal(text));
}
