using System.Globalization;
using SudoSys.Payroll.Domain.Calculation;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tests;

public class PayslipEntryTests
{
    // Mesmas tabelas e fontes de PayslipCalculatorTests; competência e pagamento em 01/2026.
    [Fact]
    public void ProventoSoDeInssAumentaApenasABaseDeInss()
    {
        var payslip = Calculate("6000.00", Earning("1000.00", inss: true, irrf: false, fgts: false)).Value;

        AssertAmounts(payslip, "7000.00", "0.00", "781.51", "346.60", "480.00", "5871.89");
        AssertBases(payslip, "7000.00", "6000.00", "6000.00");
    }

    // A redução da Lei nº 15.270/2025 usa o rendimento tributável de IRRF, não o total de proventos.
    [Fact]
    public void ReducaoDoIrrfUsaORendimentoTributavelDeIrrf()
    {
        var payslip = Calculate("4500.00", Earning("2000.00", inss: false, irrf: true, fgts: false)).Value;

        AssertAmounts(payslip, "6500.00", "0.00", "431.51", "598.61", "360.00", "5469.88");
        var reduction = Assert.Single(payslip.Irrf.Steps, step => step.Kind == StepKind.IrrfReduction);
        Assert.Equal((Amount("6500.00"), Amount("113.177500")), (reduction.Base, reduction.Value));
    }

    [Fact]
    public void DescontoQueIncideReduzAsBases()
    {
        var payslip = Calculate("6000.00", Discount("500.00", inss: true, irrf: true, fgts: true)).Value;

        AssertAmounts(payslip, "6000.00", "500.00", "571.51", "190.47", "440.00", "4738.02");
        AssertBases(payslip, "5500.00", "5500.00", "5500.00");
    }

    [Fact]
    public void DescontoSemIncidenciaSoReduzOLiquido()
    {
        var payslip = Calculate("6000.00", Discount("300.00", inss: false, irrf: false, fgts: false)).Value;

        AssertAmounts(payslip, "6000.00", "300.00", "641.51", "385.10", "480.00", "4673.39");
        AssertBases(payslip, "6000.00", "6000.00", "6000.00");
    }

    [Fact]
    public void MemoriaMostraAComposicaoDeCadaBase()
    {
        var bonus = Earning("1000.00", inss: true, irrf: false, fgts: true);
        var advance = Discount("200.00", inss: false, irrf: true, fgts: true);

        var payslip = Calculate("6000.00", bonus, advance).Value;

        var salary = new BaseComponent(null, Amount("6000.00"));
        Assert.Equal([salary, new(bonus, Amount("1000.00"))], payslip.Bases.Inss.Components);
        Assert.Equal([salary, new(advance, Amount("-200.00"))], payslip.Bases.Irrf.Components);
        Assert.Equal(
            [salary, new(bonus, Amount("1000.00")), new(advance, Amount("-200.00"))],
            payslip.Bases.Fgts.Components);
        Assert.Equal([bonus, advance], payslip.Entries);
    }

    [Theory]
    [InlineData(true, false, false, "payroll.inss_base_negative")]
    [InlineData(false, true, false, "payroll.irrf_base_negative")]
    [InlineData(false, false, true, "payroll.fgts_base_negative")]
    public void FalhaQuandoUmaBaseFicaNegativa(bool inss, bool irrf, bool fgts, string code)
    {
        var result = Calculate("1000.00", Discount("1000.01", inss, irrf, fgts));

        Assert.Equal(code, result.Error.Code);
    }

    [Fact]
    public void AceitaBaseZerada()
    {
        var payslip = Calculate("1000.00", Discount("1000.00", inss: true, irrf: true, fgts: true)).Value;

        AssertAmounts(payslip, "1000.00", "1000.00", "0.00", "0.00", "0.00", "0.00");
    }

    [Fact]
    public void LiquidoNegativoEPermitidoEFicaSinalizado()
    {
        var payslip = Calculate("1621.00", Discount("2000.00", inss: false, irrf: false, fgts: false)).Value;

        AssertAmounts(payslip, "1621.00", "2000.00", "121.58", "0.00", "129.68", "-500.58");
        Assert.True(payslip.HasNegativeNet);
    }

    [Fact]
    public void LiquidoZeradoNaoESinalizado() => Assert.False(
        Calculate("1000.00", Discount("1000.00", inss: true, irrf: true, fgts: true)).Value.HasNegativeNet);

    // O INSS segue a própria base e pode passar o rendimento tributável de IRRF: a base de cálculo zera.
    [Fact]
    public void InssMaiorQueORendimentoDeIrrfNaoImpedeOCalculo()
    {
        var payslip = Calculate("3000.00", Discount("2900.00", inss: false, irrf: true, fgts: false)).Value;

        AssertAmounts(payslip, "3000.00", "2900.00", "248.60", "0.00", "240.00", "-148.60");
    }

    [Theory]
    [InlineData(" ", "10.00", "payroll.entry_description_required")]
    [InlineData("Avulso", "0.00", "payroll.entry_amount_not_positive")]
    [InlineData("Avulso", "-1.00", "payroll.entry_amount_not_positive")]
    [InlineData("Avulso", "10.001", "payroll.entry_precision")]
    public void RecusaLancamentoInvalido(string description, string amount, string code)
    {
        var entry = new PayslipEntry(description, EntryType.Earning, Amount(amount), true, true, true);

        var result = Calculate("1000.00", entry);

        Assert.Equal(code, result.Error.Code);
    }

    [Fact]
    public void RecusaTipoDeLancamentoDesconhecido()
    {
        var entry = new PayslipEntry("Avulso", (EntryType)2, Amount("10.00"), true, true, true);

        Assert.Equal("payroll.entry_type_invalid", Calculate("1000.00", entry).Error.Code);
    }

    // Um provento não pode compensar salário negativo.
    [Fact]
    public void RecusaSalarioNegativoMesmoComProventos()
    {
        var result = Calculate("-1.00", Earning("1000.00", inss: true, irrf: true, fgts: true));

        Assert.Equal("payroll.salary_negative", result.Error.Code);
    }

    private static void AssertAmounts(
        Payslip payslip, string gross, string discounts, string inss, string irrf, string fgts, string net) =>
        Assert.Equal(
            (Amount(gross), Amount(discounts), Amount(inss), Amount(irrf), Amount(fgts), Amount(net)),
            (payslip.Gross, payslip.Discounts, payslip.Inss.Total, payslip.Irrf.Total, payslip.Fgts.Total,
                payslip.Net));

    private static void AssertBases(Payslip payslip, string inss, string irrf, string fgts) =>
        Assert.Equal(
            (Amount(inss), Amount(irrf), Amount(fgts)),
            (payslip.Bases.Inss.Total, payslip.Bases.Irrf.Total, payslip.Bases.Fgts.Total));

    private static PayslipEntry Earning(string amount, bool inss, bool irrf, bool fgts) =>
        new("Provento avulso", EntryType.Earning, Amount(amount), inss, irrf, fgts);

    private static PayslipEntry Discount(string amount, bool inss, bool irrf, bool fgts) =>
        new("Desconto avulso", EntryType.Discount, Amount(amount), inss, irrf, fgts);

    private static Result<Payslip> Calculate(string salary, params PayslipEntry[] entries) =>
        PayslipCalculator.Calculate(
            OfficialTables.Month(2026, 1),
            OfficialTables.Month(2026, 1),
            Amount(salary),
            entries,
            0,
            OfficialTables.All,
            RoundingPolicy.Provisional);

    private static Money Amount(string text) => new(decimal.Parse(text, CultureInfo.InvariantCulture));
}
