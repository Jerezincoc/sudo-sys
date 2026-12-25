using SudoSys.Payroll.Domain.Rubrics;

namespace SudoSys.Payroll.Domain.Tests;

public class FormulaTests
{
    private sealed class Scope : IFormulaScope
    {
        public decimal? Variable(string name) => name switch
        {
            "SB" => 2200m,
            "SH" => 10m,
            "REF" => 10m,
            "FATOR" => 1.5m,
            "DEP" => 0m,
            _ => null,
        };

        public decimal RubricValue(int code) => code * 10m;

        public decimal RubricReference(int code) => code;
    }

    [Theory]
    [InlineData("SH*FATOR*REF", "150")]
    [InlineData("sh * fator * ref", "150")]
    [InlineData("1+2*3", "7")]
    [InlineData("(1+2)*3", "9")]
    [InlineData("10-4-3", "3")]
    [InlineData("10-(4-3)", "9")]
    [InlineData("100/10/2", "5")]
    [InlineData("-SB*0,06", "-132.00")]
    [InlineData("MIN(SB*0,06;100)", "100")]
    [InlineData("MAX(1;2;3)", "3")]
    [InlineData("ABS(-4)", "4")]
    [InlineData("ARRED(10/3;2)", "3.33")]
    [InlineData("TRUNCAR(2/3;2)", "0.66")]
    [InlineData("SE(DEP>0;SB/DEP;0)", "0")]
    [InlineData("SE(SB>=2200;1;2)", "1")]
    [InlineData("SE(SB<>2200;1;2)", "2")]
    [InlineData("V(50)+R(7)", "507")]
    public void CalculaExpressoes(string text, string expected)
    {
        var formula = Formula.Parse(text).Value;

        Assert.Equal(
            decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture),
            formula.Evaluate(new Scope()).Value);
    }

    [Theory]
    [InlineData("sh * fator*ref", "SH*FATOR*REF")]
    [InlineData("((SB))+(1*2)", "SB+1*2")]
    [InlineData("10-(4-3)", "10-(4-3)")]
    [InlineData("10-4-3", "10-4-3")]
    [InlineData("-(SB+1)", "-(SB+1)")]
    [InlineData("se( dep > 0 ; v( 5 ) ; 0,5 )", "SE(DEP>0;V(5);0,5)")]
    public void GravaUmaUnicaFormaCanonica(string text, string canonical)
    {
        var formula = Formula.Parse(text).Value;

        Assert.Equal(canonical, formula.Text);
        Assert.Equal(canonical, Formula.Parse(formula.Text).Value.Text);
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("SB*", "unexpected")]
    [InlineData("SB SB", "unexpected")]
    [InlineData("SB*1.5", "decimal_point")]
    [InlineData("1,", "number")]
    [InlineData("XYZ+1", "unknown_name")]
    [InlineData("EXEC(1)", "unknown_function")]
    [InlineData("MIN(1)", "arguments")]
    [InlineData("ARRED(1;7)", "arguments")]
    [InlineData("SE(SB;1;2)", "condition_expected")]
    [InlineData("SB>1", "unexpected")]
    [InlineData("V(1,5)", "rubric_code")]
    [InlineData("V(SB)", "number")]
    [InlineData("(SB", "expected")]
    [InlineData("99999999999999999999999999999999", "number")]
    public void RecusaTextoInvalido(string text, string code) =>
        Assert.Equal($"payroll.formula.{code}", Formula.Parse(text).Error.Code);

    [Theory]
    [InlineData("-TP+5000")]
    [InlineData("-(SB+TP)")]
    public void OMenosNaFrenteNaoEscondeDependencias(string text) =>
        Assert.Contains("TP", Formula.Parse(text).Value.Variables);

    [Fact]
    public void OMenosNaFrenteNaoEscondeRubricasCitadas()
    {
        var formula = Formula.Parse("-V(2)-(-R(3))").Value;

        Assert.Equal([2], formula.ValueCodes);
        Assert.Equal([3], formula.ReferenceCodes);
    }

    [Fact]
    public void CaractereNuloNaoViraOperador() =>
        Assert.True(Formula.Parse("\0SB").IsFailure);

    [Fact]
    public void LimitaTamanhoProfundidadeETermos()
    {
        Assert.Equal("payroll.formula.too_long", Formula.Parse(new string('1', 501)).Error.Code);
        Assert.Equal("payroll.formula.too_deep", Formula.Parse(new string('(', 200) + "1").Error.Code);
        Assert.Equal("payroll.formula.too_deep", Formula.Parse(new string('-', 400) + "1").Error.Code);
        Assert.Equal(
            "payroll.formula.too_complex", Formula.Parse(string.Join('+', Enumerable.Repeat("1", 150))).Error.Code);
    }

    [Theory]
    [InlineData("1/DEP", "division_by_zero")]
    [InlineData("HM*2", "variable_unavailable")]
    [InlineData("9999999999999999999999999999*99999", "overflow")]
    public void ErroDeExecucaoViraResultado(string text, string code) =>
        Assert.Equal($"payroll.formula.{code}", Formula.Parse(text).Value.Evaluate(new Scope()).Error.Code);
}
