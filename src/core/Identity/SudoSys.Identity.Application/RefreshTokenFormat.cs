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
    private const int OfficeLength = 32;
    private const int Length = OfficeLength + 1 + 43;

    public static string New(OfficeId officeId) =>
        $"{officeId.Value:N}.{Convert.ToBase64String(RandomNumberGenerator.GetBytes(SecretBytes))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_')}";

    /// <summary>O escritório só serve para onde procurar; quem autentica é o hash.</summary>
    public static bool TryReadOffice(string? token, out OfficeId officeId)
    {
        officeId = default;
        if (token?.Length != Length || token[OfficeLength] != '.'
            || !Guid.TryParseExact(token.AsSpan(0, OfficeLength), "N", out var value))
        {
            return false;
        }

        var office = OfficeId.From(value);
        officeId = office.IsSuccess ? office.Value : default;
        return office.IsSuccess;
    }

    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
