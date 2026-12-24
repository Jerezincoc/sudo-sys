using System.Security.Cryptography;
using SudoSys.Api.Backup;

namespace SudoSys.Api.IntegrationTests;

public sealed class BackupArchiveTests
{
    private const string Password = "senha-do-backup-1";
    private const int Chunk = BackupCipher.ChunkSize;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(Chunk - 1)]
    [InlineData(Chunk)]
    [InlineData(Chunk * 3 + 17)]
    public async Task WhatIsWrittenIsReadBack(int size)
    {
        var dump = RandomNumberGenerator.GetBytes(size);
        var file = await WriteAsync(dump);

        var verified = await BackupArchive.VerifyAsync(file, Password);
        var copy = new MemoryStream();
        file.Position = 0;
        await BackupArchive.CopyDumpAsync(file, Password, verified, copy);

        Assert.Equal(dump, copy.ToArray());
        Assert.Equal(size, verified.DumpLength);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(dump)), verified.DumpSha256);
        Assert.Equal(["a", "b"], verified.Migrations["identity"]);
    }

    [Fact]
    public async Task TheFileNeverHoldsThePlainDumpNorRepeatsItself()
    {
        var dump = "CPF 000.000.000-00 de teste "u8.ToArray();

        var first = (await WriteAsync(dump)).ToArray();
        var second = (await WriteAsync(dump)).ToArray();

        Assert.Equal(-1, first.AsSpan().IndexOf(dump.AsSpan(0, 8)));
        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task WrongPasswordIsRefused()
    {
        var file = await WriteAsync(new byte[100]);

        await Assert.ThrowsAsync<BackupException>(() => BackupArchive.VerifyAsync(file, "outra-senha-qualquer"));
    }

    [Theory]
    [InlineData("flip-header")]
    [InlineData("flip-body")]
    [InlineData("truncate-byte")]
    [InlineData("truncate-chunk")]
    [InlineData("append")]
    [InlineData("swap-chunks")]
    [InlineData("not-a-backup")]
    [InlineData("empty")]
    public async Task DamagedFilesAreRefused(string damage)
    {
        var bytes = (await WriteAsync(RandomNumberGenerator.GetBytes(Chunk * 2 + 100))).ToArray();
        const int Frame = Chunk + BackupCipher.TagSize;
        const int Header = BackupCipher.HeaderSize;
        switch (damage)
        {
            case "flip-header": bytes[Header - 1] ^= 1; break;
            case "flip-body": bytes[Header + Frame + 5] ^= 1; break;
            case "truncate-byte": bytes = bytes[..^1]; break;
            case "truncate-chunk": bytes = bytes[..(Header + Frame * 2)]; break;
            case "append": bytes = [.. bytes, 0]; break;
            case "swap-chunks":
                bytes = [.. bytes[..Header], .. bytes[(Header + Frame)..(Header + Frame * 2)],
                    .. bytes[Header..(Header + Frame)], .. bytes[(Header + Frame * 2)..]];
                break;
            case "not-a-backup": bytes = RandomNumberGenerator.GetBytes(500); break;
            default: bytes = []; break;
        }

        await Assert.ThrowsAsync<BackupException>(() => BackupArchive.VerifyAsync(new MemoryStream(bytes), Password));
    }

    [Fact]
    public async Task ShortPasswordCannotProtectABackup() =>
        await Assert.ThrowsAsync<BackupException>(
            () => BackupArchive.WriteAsync(new MemoryStream(), "curta", new MemoryStream(), Manifest()));

    internal static BackupManifest Manifest() => new(
        BackupManifest.CurrentVersion, DateTimeOffset.UtcNow, "1.0.0", "16.0", "16.0",
        new Dictionary<string, IReadOnlyList<string>> { ["identity"] = ["a", "b"] }, 0, string.Empty);

    private static async Task<MemoryStream> WriteAsync(byte[] dump)
    {
        var file = new MemoryStream();
        await BackupArchive.WriteAsync(file, Password, new MemoryStream(dump), Manifest());
        file.Position = 0;
        return file;
    }
}
