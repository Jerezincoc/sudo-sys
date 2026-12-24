using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;

namespace SudoSys.Api.Backup;

/// <summary>
/// Conteúdo cifrado: dump | manifesto (JSON UTF-8) | tamanho do manifesto (4 bytes, big-endian).
/// O manifesto vai depois para o dump não precisar passar pelo disco em claro.
/// </summary>
public static class BackupArchive
{
    private const int MaxManifest = 256 * 1024;
    private const int Tail = MaxManifest + 4;

    public static async Task<BackupManifest> WriteAsync(
        Stream output, string password, Stream dump, BackupManifest manifest, CancellationToken token = default)
    {
        using var writer = await BackupCipher.Writer.CreateAsync(output, password, token);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[BackupCipher.ChunkSize];
        long length = 0;
        int read;
        while ((read = await dump.ReadAsync(buffer, token)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            length += read;
            await writer.WriteAsync(buffer.AsMemory(0, read), token);
        }

        var complete = manifest with { DumpLength = length, DumpSha256 = Convert.ToHexStringLower(hash.GetHashAndReset()) };
        var json = JsonSerializer.SerializeToUtf8Bytes(complete, JsonSerializerOptions.Web);
        if (json.Length > MaxManifest)
        {
            throw new BackupException("Manifesto grande demais.");
        }

        var size = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(size, json.Length);
        await writer.WriteAsync(json, token);
        await writer.WriteAsync(size, token);
        await writer.CompleteAsync(token);
        return complete;
    }

    /// <summary>Lê o arquivo inteiro: autentica cada bloco e confere o tamanho e o SHA-256 do dump.</summary>
    public static async Task<BackupManifest> VerifyAsync(
        Stream input, string password, CancellationToken token = default)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var pending = new byte[Tail + BackupCipher.ChunkSize];
        var buffered = 0;
        long length = 0;
        await foreach (var chunk in BackupCipher.ReadAsync(input, password, token))
        {
            chunk.CopyTo(pending.AsMemory(buffered));
            buffered += chunk.Length;
            var excess = buffered - Tail;
            if (excess > 0)
            {
                hash.AppendData(pending, 0, excess);
                length += excess;
                pending.AsSpan(excess, Tail).CopyTo(pending);
                buffered = Tail;
            }
        }

        var size = buffered >= 4 ? BinaryPrimitives.ReadInt32BigEndian(pending.AsSpan(buffered - 4)) : -1;
        if (size < 0 || size > buffered - 4)
        {
            throw new BackupException("Backup sem manifesto válido.");
        }

        var rest = buffered - 4 - size;
        hash.AppendData(pending, 0, rest);
        length += rest;
        var manifest = Parse(pending.AsSpan(rest, size));
        if (manifest.DumpLength != length
            || manifest.DumpSha256 != Convert.ToHexStringLower(hash.GetHashAndReset()))
        {
            throw new BackupException("O dump não confere com o manifesto.");
        }

        return manifest;
    }

    /// <summary>Entrega só o dump de um arquivo já verificado.</summary>
    public static async Task CopyDumpAsync(
        Stream input, string password, BackupManifest verified, Stream output, CancellationToken token = default)
    {
        var remaining = verified.DumpLength;
        await foreach (var chunk in BackupCipher.ReadAsync(input, password, token))
        {
            var take = (int)Math.Min(remaining, chunk.Length);
            await output.WriteAsync(chunk[..take], token);
            remaining -= take;
        }

        if (remaining != 0)
        {
            throw new BackupException("O arquivo mudou durante a restauração.");
        }
    }

    private static BackupManifest Parse(ReadOnlySpan<byte> json)
    {
        BackupManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<BackupManifest>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            manifest = null;
        }

        if (manifest is null)
        {
            throw new BackupException("Backup sem manifesto válido.");
        }

        return manifest.Version == BackupManifest.CurrentVersion
            ? manifest
            : throw new BackupException($"Manifesto versão {manifest.Version} desconhecido por esta versão.");
    }
}
