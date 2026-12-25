using SudoSys.Payroll.Domain.Calculation;
using SudoSys.Payroll.Domain.Rubrics;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Domain.Tests;

public class RubricEngineTests
{
    private static readonly Competencia Month = OfficialTables.Month(2026, 3);

    private static RubricDefinition Rubric(
        string formula, RubricType type = RubricType.Earning, RubricInput input = RubricInput.Automatic,
        bool inss = true, bool irrf = true, bool fgts = true, decimal factor = 1m)
    {
        var defined = Rubrics.Rubric.Define(new RubricData(
            "Rubrica", type, input, RubricClass.Other, null, factor, formula, inss, irrf, fgts, AverageBasis.None));
        Assert.True(defined.IsSuccess, defined.Error.Message);
        return defined.Value;
    }

    private static RubricDefinition Info(string formula) =>
        Rubric(formula, RubricType.Informative, inss: false, irrf: false, fgts: false);

    private static RubricContext Context(decimal salary = 3000m, decimal? hours = 220m) =>
        new(new Money(salary), new Money(salary), 0, 31, hours, new Money(1621m), 26, 5);

    private static Result<RubricResult> Run(
        Dictionary<int, RubricDefinition> catalog, RubricContext? context = null, params RubricLaunch[] launches) =>
        RubricEngine.Calculate(
            context ?? Context(), catalog, launches, new Taxes(), RoundingPolicy.Provisional);

    // As mesmas calculadoras do holerite atual, ligadas ao motor.
    private sealed class Taxes(int dependents = 0) : ITaxRules
    {
        public Result<Money> Inss(Money incomeBase)
        {
            var result = InssCalculator.Calculate(
                Month, incomeBase, OfficialTables.All.Inss, RoundingPolicy.Provisional);
            return Result.Success(result.Value.Total);
        }

        public Result<Money> Irrf(Money taxableIncome, Money inss)
        {
            var result = IrrfCalculator.FromSeparateBases(
                Month, taxableIncome, inss, dependents, OfficialTables.All.Irrf, RoundingPolicy.Provisional);
            return Result.Success(result.Value.Total);
        }

        public Result<Money> Fgts(Money incomeBase)
        {
            var result = FgtsCalculator.Calculate(
                Month, incomeBase, OfficialTables.All.Fgts, RoundingPolicy.Provisional);
            return Result.Success(result.Value.Total);
        }
    }

    [Theory]
    [InlineData(1621)]
    [InlineData(3000)]
    [InlineData(7000)]
    [InlineData(20000)]
    public void SemRubricasDaOMesmoResultadoDoHoleriteAtual(int salary)
    {
        var expected = PayslipCalculator.Calculate(
            Month, Month, new Money(salary), 0, OfficialTables.All, RoundingPolicy.Provisional).Value;

        var result = Run([], Context(salary)).Value;

        Assert.Equal(expected.Net, result.Net);
        Assert.Equal(expected.Inss.Total, result.Inss);
        Assert.Equal(expected.Irrf.Total, result.Irrf);
        Assert.Equal(expected.Fgts.Total, result.Fgts);
    }

    [Fact]
    public void RubricasEquivalemAosLancamentosAvulsosDoHoleriteAtual()
    {
        var catalog = new Dictionary<int, RubricDefinition>
        {
            [50] = Rubric("SH*FATOR*REF", input: RubricInput.Hours, factor: 1.5m),
            [60] = Rubric("SD*REF", RubricType.Deduction, RubricInput.Days),
        };

        var result = Run(catalog, null, new RubricLaunch(50, Reference: 10), new RubricLaunch(60, Reference: 2)).Value;
        var expected = PayslipCalculator.Calculate(
            Month, Month, new Money(3000),
            [
                new PayslipEntry("HE", EntryType.Earning, new Money(204.55m), true, true, true),
                new PayslipEntry("Falta", EntryType.Discount, new Money(200m), true, true, true),
            ],
            0, OfficialTables.All, RoundingPolicy.Provisional).Value;

        Assert.Equal([204.55m, 200.00m], result.Lines.Select(line => line.Amount.Amount));
        Assert.Equal(expected.Gross, result.Earnings);
        Assert.Equal(expected.Net, result.Net);
        Assert.Equal(expected.Fgts.Total, result.Fgts);
    }

    [Fact]
    public void CalculaNaOrdemDasDependenciasEGuardaAMemoria()
    {
        // O código menor depende do maior e do total de proventos: a ordem não é a dos códigos.
        var catalog = new Dictionary<int, RubricDefinition>
        {
            [1] = Rubric("TP*0,1", RubricType.Deduction, inss: false, irrf: false, fgts: false),
            [2] = Rubric("V(3)*2"),
            [3] = Rubric("SB*0,1"),
            [4] = Info("LIQ+TD"),
        };

        var result = Run(catalog, null, new(1), new(2), new(3), new(4)).Value;

        Assert.Equal(3900m, result.Earnings.Amount);
        Assert.Equal(390m, result.Lines[0].Amount.Amount);
        Assert.Equal(3900m, result.Lines[0].Inputs["TP"]);
        Assert.Equal(300m, result.Lines[1].Inputs["V(3)"]);
        Assert.Equal(result.Earnings, result.Lines[3].Amount);
    }

    [Fact]
    public void RubricaCitadaENaoLancadaValeZeroELancamentosRepetidosSomam()
    {
        var catalog = new Dictionary<int, RubricDefinition>
        {
            [10] = Rubric("VALOR", input: RubricInput.Value),
            [20] = Rubric("V(10)+V(30)"),
            [30] = Rubric("100"),
        };

        var result = Run(catalog, null, new(10, Value: 5), new(10, Value: 7), new(20)).Value;

        Assert.Equal([5m, 7m, 12m], result.Lines.Select(line => line.Amount.Amount));
    }

    [Fact]
    public void SiglaSemDadoSoImpedeQuemAUsa()
    {
        var catalog = new Dictionary<int, RubricDefinition> { [50] = Rubric("SH") };

        Assert.True(Run(catalog, Context(hours: null)).IsSuccess);
        var failed = Run(catalog, Context(hours: null), new RubricLaunch(50));
        Assert.Equal("payroll.formula.variable_unavailable", failed.Error.Code);
        Assert.StartsWith("Rubric 50:", failed.Error.Message);
    }

    [Theory]
    [InlineData("0-1", "payroll.rubric.negative_result")]
    [InlineData("SB*9", "payroll.inss_base_negative")]
    public void RecusaValorOuBaseNegativa(string formula, string code)
    {
        var catalog = new Dictionary<int, RubricDefinition>
        {
            [1] = Rubric(formula, RubricType.Deduction, irrf: false, fgts: false),
        };

        Assert.Equal(code, Run(catalog, null, new RubricLaunch(1)).Error.Code);
    }

    [Fact]
    public void RecusaRubricaInexistenteEDigitacaoNegativa()
    {
        var catalog = new Dictionary<int, RubricDefinition> { [1] = Rubric("1") };

        Assert.Equal("payroll.rubric.unknown", Run(catalog, null, new RubricLaunch(2)).Error.Code);
        Assert.Equal("payroll.rubric.input_negative", Run(catalog, null, new RubricLaunch(1, -1)).Error.Code);
    }

    [Theory]
    // Provento que usa o total de proventos.
    [InlineData("TP*0,1", RubricType.Earning)]
    // Provento com INSS que usa a própria base ou o próprio INSS.
    [InlineData("BINSS*0,1", RubricType.Earning)]
    [InlineData("INSS", RubricType.Earning)]
    // Desconto que usa o total de descontos ou o líquido.
    [InlineData("TD*0,1", RubricType.Deduction)]
    [InlineData("LIQ", RubricType.Deduction)]
    [InlineData("V(1)+1", RubricType.Earning)]
    public void RecusaFormulaCircular(string formula, RubricType type)
    {
        var catalog = new Dictionary<int, RubricDefinition> { [1] = Rubric(formula, type) };

        Assert.Equal("payroll.rubric.cycle", RubricCatalog.Validate(catalog).Error.Code);
        Assert.Equal("payroll.rubric.cycle", Run(catalog, null, new RubricLaunch(1)).Error.Code);
    }

    [Fact]
    public void IncidenciaDeOutraRubricaPodeFecharUmCicloEOErroMostraOCaminho()
    {
        var catalog = new Dictionary<int, RubricDefinition>
        {
            [1] = Rubric("BINSS*0,1", inss: false),
            [2] = Rubric("V(1)", inss: false),
        };
        Assert.True(RubricCatalog.Validate(catalog).IsSuccess);

        catalog[2] = Rubric("V(1)");

        Assert.Equal(
            "Circular formula: 1 -> BINSS -> 2 -> 1.", RubricCatalog.Validate(catalog).Error.Message);
    }

    [Fact]
    public void RecusaValorGrandeDemaisDigitacaoTrocadaEFatorAusente()
    {
        var catalog = new Dictionary<int, RubricDefinition>
        {
            [1] = Rubric("50000000000000000000000000000"),
            [2] = Rubric("VALOR", input: RubricInput.Value),
        };

        Assert.Equal("payroll.formula.overflow", Run(catalog, null, new RubricLaunch(1)).Error.Code);
        Assert.Equal("payroll.rubric.input_mismatch", Run(catalog, null, new RubricLaunch(2, 10)).Error.Code);
        Assert.Equal("payroll.rubric.factor_required", Define(new(
            "X", RubricType.Earning, RubricInput.Hours, RubricClass.Other, null, null, "SH*FATOR*REF", true, true,
            true, AverageBasis.None)));
    }

    [Fact]
    public void CatalogoRecusaCitacaoDeRubricaInexistente() =>
        Assert.Equal(
            "payroll.rubric.unknown_reference",
            RubricCatalog.Validate(new Dictionary<int, RubricDefinition> { [1] = Rubric("R(9)") }).Error.Code);

    [Theory]
    [InlineData("REF", RubricInput.Value, "ref_without_input")]
    [InlineData("VALOR", RubricInput.Automatic, "value_without_input")]
    public void CadastroExigeEntradaCompativelComAFormula(string formula, RubricInput input, string code) =>
        Assert.Equal($"payroll.rubric.{code}", Define(new(
            "X", RubricType.Earning, input, RubricClass.Other, null, 1, formula, true, true, true, AverageBasis.None)));

    [Fact]
    public void CadastroNaoPresumeNada()
    {
        var valid = new RubricData(
            "HE 50%", RubricType.Earning, RubricInput.Hours, RubricClass.Overtime, "1003", 1.5m,
            "SH*FATOR*REF", true, true, true, AverageBasis.Reference);
        Assert.True(Rubrics.Rubric.Define(valid).IsSuccess);

        Assert.Equal("payroll.rubric.name_invalid", Define(valid with { Name = " " }));
        Assert.Equal("payroll.rubric.type_invalid", Define(valid with { Type = null }));
        Assert.Equal("payroll.rubric.input_invalid", Define(valid with { Input = (RubricInput)9 }));
        Assert.Equal("payroll.rubric.nature_invalid", Define(valid with { Nature = "12" }));
        Assert.Equal("payroll.rubric.factor_invalid", Define(valid with { Factor = -1 }));
        Assert.Equal("payroll.rubric.incidences_required", Define(valid with { Inss = null }));
        Assert.Equal("payroll.rubric.informative_incidence", Define(valid with { Type = RubricType.Informative }));
        Assert.Equal("payroll.rubric.average_required", Define(valid with { VacationAverage = null }));
        Assert.Equal("payroll.rubric.average_not_earning", Define(valid with { Type = RubricType.Deduction }));
        Assert.Equal(
            "payroll.rubric.average_without_reference",
            Define(valid with { Input = RubricInput.Automatic, Formula = "SB" }));
        Assert.Equal("payroll.formula.empty", Define(valid with { Formula = null }));
    }

    private static string Define(RubricData data) => Rubrics.Rubric.Define(data).Error.Code;
}
