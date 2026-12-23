using System.Security.Cryptography;
using System.Text;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Application;

/// <summary>
/// <c>officeId.segredo</c>, com 32 bytes aleatórios. O banco guarda só o SHA-256 do token inteiro,
/// então trocar o escritório invalida o token.
/// </summary>
internal static class RefreshTokenFormat
{
    private const int SecretBytes = 32;

    public static string New(OfficeId officeId) =>
        $"{officeId.Value:N}.{Convert.ToBase64String(RandomNumberGenerator.GetBytes(SecretBytes))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_')}";

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
