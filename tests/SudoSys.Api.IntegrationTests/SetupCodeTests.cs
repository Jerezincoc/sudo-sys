using SudoSys.Api.Security;

namespace SudoSys.Api.IntegrationTests;

public sealed class SetupCodeTests
{
    [Fact]
    public void EachProcessHasItsOwnRandomCodeAndPrintsIt()
    {
        var code = new SetupCode();
        using var console = new StringWriter();

        code.Announce(console);

        Assert.Equal(24, code.Value.Length);
        Assert.NotEqual(code.Value, new SetupCode().Value);
        Assert.Contains(code.Value, console.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void WorksOnlyOnce()
    {
        var code = new SetupCode();
        Assert.True(code.Matches(code.Value));

        code.Consume();

        Assert.False(code.Matches(code.Value));
    }
}
