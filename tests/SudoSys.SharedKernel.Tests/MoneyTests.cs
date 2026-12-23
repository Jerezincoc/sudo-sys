namespace SudoSys.SharedKernel.Tests;

public class MoneyTests
{
    [Fact]
    public void AddsSubtractsAndMultipliesWithoutRounding()
    {
        Assert.Equal(new Money(0.3m), new Money(0.1m) + new Money(0.2m));
        Assert.Equal(new Money(-0.05m), new Money(0.10m) - new Money(0.15m));
        Assert.Equal(new Money(0.333m), new Money(1m) * 0.333m);
        Assert.Equal(Money.Zero, default);
    }

    [Fact]
    public void ComparesByAmount()
    {
        var one = new Money(1m);
        var two = new Money(2m);

        Assert.True(one < two);
        Assert.True(one <= two);
        Assert.True(two > one);
        Assert.True(two >= one);
        Assert.Equal(0, one.CompareTo(new Money(1.00m)));
        Assert.Equal(one, new Money(1.00m));
    }

    // Padrão provisório: 2 casas, meio centavo para longe do zero.
    [Theory]
    [InlineData("2.345", "2.35")]
    [InlineData("2.355", "2.36")]
    [InlineData("-2.345", "-2.35")]
    [InlineData("2.3449999", "2.34")]
    public void DefaultPolicyRoundsHalfAwayFromZeroToCents(string amount, string expected)
    {
        Assert.Equal(Parse(expected), RoundingPolicy.Provisional.Apply(Parse(amount)));
    }

    [Fact]
    public void PolicyIsParameterizable()
    {
        var policy = new RoundingPolicy(0, MidpointRounding.ToEven);

        Assert.Equal(new Money(2m), policy.Apply(new Money(2.5m)));
    }

    [Theory]
    [InlineData(-1, MidpointRounding.AwayFromZero)]
    [InlineData(29, MidpointRounding.AwayFromZero)]
    [InlineData(2, (MidpointRounding)99)]
    public void PolicyRejectsInvalidParameters(int decimals, MidpointRounding mode)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new RoundingPolicy(decimals, mode));
    }

    private static Money Parse(string value) =>
        new(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture));
}
