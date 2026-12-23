using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using SudoSys.Identity.Application;

namespace SudoSys.Identity.Infrastructure;

/// <summary>PBKDF2 padrão do ASP.NET Core Identity (PROP-001 D2). Sem criptografia própria.</summary>
public sealed class IdentityPasswordHasher : IPasswordHasher
{
    private static readonly object NoUser = new();

    private readonly PasswordHasher<object> _hasher = new();
    private readonly string _dummyHash;

    public IdentityPasswordHasher() => _dummyHash = Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

    public string Hash(string password) => _hasher.HashPassword(NoUser, password);

    public bool Verify(string? passwordHash, string password)
    {
        var stored = string.IsNullOrEmpty(passwordHash) ? _dummyHash : passwordHash;
        try
        {
            var matches = _hasher.VerifyHashedPassword(NoUser, stored, password) != PasswordVerificationResult.Failed;
            return matches && !string.IsNullOrEmpty(passwordHash);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
