namespace SudoSys.SharedKernel.Tests;

public class CompetenciaTests
{
    [Fact]
    public void ParsesAndFormatsMonthAndYear()
    {
        var competencia = Competencia.Parse("03/2026").Value;

        Assert.Equal(2026, competencia.Year);
        Assert.Equal(3, competencia.Month);
        Assert.Equal("03/2026", competencia.ToString());
        Assert.Equal(Competencia.Create(2026, 3).Value, competencia);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("3/2026")]
    [InlineData("13/2026")]
    [InlineData("00/2026")]
    [InlineData("03/0000")]
    [InlineData("03-2026")]
    [InlineData("2026/03")]
    [InlineData(" 03/2026")]
    [InlineData("+3/2026")]
    [InlineData("03/20 6")]
    [InlineData("\u0660\u0663/2026")] // dígitos não ASCII
    public void RejectsInvalidText(string? text)
    {
        Assert.Equal("competencia.invalid", Competencia.Parse(text).Error.Code);
    }

    [Theory]
    [InlineData(2026, 0)]
    [InlineData(2026, 13)]
    [InlineData(0, 1)]
    [InlineData(10000, 1)]
    public void RejectsOutOfRangeValues(int year, int month)
    {
        Assert.True(Competencia.Create(year, month).IsFailure);
    }

    [Fact]
    public void MovesAcrossYearBoundaries()
    {
        Assert.Equal("01/2027", Competencia.Parse("12/2026").Value.Next().ToString());
        Assert.Equal("12/2025", Competencia.Parse("01/2026").Value.Previous().ToString());
        Assert.Equal("04/2026", Competencia.Parse("03/2026").Value.Next().ToString());
    }

    [Fact]
    public void DoesNotMovePastTheSupportedRange()
    {
        Assert.Throws<InvalidOperationException>(() => Competencia.Parse("12/9999").Value.Next());
        Assert.Throws<InvalidOperationException>(() => Competencia.Parse("01/0001").Value.Previous());
    }

    [Fact]
    public void OrdersByYearThenMonth()
    {
        var december = Competencia.Parse("12/2025").Value;
        var january = Competencia.Parse("01/2026").Value;

        Assert.True(december < january);
        Assert.True(december <= january);
        Assert.True(january > december);
        Assert.True(january >= december);
        Assert.Equal(0, january.CompareTo(Competencia.Create(2026, 1).Value));
        Assert.True(january.CompareTo(null) > 0);
    }
}
