using SudoSys.Identity.Infrastructure;

namespace SudoSys.Identity.IntegrationTests;

public sealed class PasswordHasherTests
{
    private static readonly IdentityPasswordHasher Hasher = new();

    [Fact]
    public void VerifiesOnlyTheRightPassword()
    {
        var hash = Hasher.Hash("uma senha longa");

        Assert.DoesNotContain("uma senha longa", hash, StringComparison.Ordinal);
        Assert.True(Hasher.Verify(hash, "uma senha longa"));
        Assert.False(Hasher.Verify(hash, "uma senha longa "));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("não é base64 !!!")]
    [InlineData("AQ==")]
    public void MissingOrCorruptHashNeverAuthenticates(string? hash) =>
        Assert.False(Hasher.Verify(hash, "qualquer senha"));
}
