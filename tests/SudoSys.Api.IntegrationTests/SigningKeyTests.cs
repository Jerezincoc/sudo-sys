using SudoSys.Api.Security;

namespace SudoSys.Api.IntegrationTests;

public sealed class SigningKeyTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"sudosys-key-{Guid.NewGuid():N}");

    [Fact]
    public void GeneratesAPrivateFileOnceAndReadsItAgain()
    {
        var first = SigningKey.Load(null, () => _directory);
        var second = SigningKey.Load(null, () => _directory);

        Assert.True(first.Length >= 32);
        Assert.Equal(first, second);
        Assert.Single(Directory.GetFiles(_directory));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(Path.Combine(_directory, SigningKey.FileName)));
        }
    }

    [Fact]
    public void EnvironmentKeyWinsAndShortKeysAreRefused()
    {
        Assert.Equal(32, SigningKey.Load(new string('k', 32), () => _directory).Length);
        Assert.Throws<InvalidOperationException>(() => SigningKey.Load(new string('k', 31), () => _directory));
        Assert.Throws<InvalidOperationException>(() => SigningKey.Load(string.Empty, () => _directory));
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public void ShortOrExposedKeyFileIsRefused()
    {
        Directory.CreateDirectory(_directory);
        var path = Path.Combine(_directory, SigningKey.FileName);
        File.WriteAllText(path, "curta");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        Assert.Throws<InvalidOperationException>(() => SigningKey.Load(null, () => _directory));

        if (!OperatingSystem.IsWindows())
        {
            File.WriteAllText(path, new string('k', 64));
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead);
            Assert.Throws<InvalidOperationException>(() => SigningKey.Load(null, () => _directory));
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
