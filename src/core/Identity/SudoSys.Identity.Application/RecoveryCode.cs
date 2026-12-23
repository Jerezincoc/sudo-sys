using System.Security.Cryptography;
using System.Text;

namespace SudoSys.Identity.Application;

/// <summary>
/// Código de recuperação do MASTER: 160 bits aleatórios em grupos de 4, sem 0/O e 1/I. Por ser
/// aleatório e longo, SHA-256 basta para guardá-lo.
/// </summary>
internal static class RecoveryCode
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int Length = 32;

    public static string New() => string.Join(
        '-',
        Enumerable.Range(0, Length / 4).Select(_ => RandomNumberGenerator.GetString(Alphabet, 4)));

    public static string Hash(string code) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(code))));

    public static bool Matches(string? code, string hash) => code is not null
        && CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Hash(code)), Encoding.ASCII.GetBytes(hash));

    // Quem digita pode omitir os hífens ou usar minúsculas.
    private static string Normalize(string code) => new(
        code.Where(character => character != '-' && !char.IsWhiteSpace(character))
            .Select(char.ToUpperInvariant)
            .ToArray());
}
