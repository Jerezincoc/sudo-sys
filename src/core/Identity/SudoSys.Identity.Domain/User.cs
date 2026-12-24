using System.Globalization;
using System.Text;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Domain;

public sealed class User
{
    /// <summary>Em caracteres Unicode, a mesma contagem do <c>varchar</c> do PostgreSQL.</summary>
    public const int MaxDisplayNameLength = 120;

    private User()
    {
        UserName = null!;
        DisplayName = null!;
        CompanyScope = null!;
    }

    private User(
        UserId id,
        OfficeId officeId,
        string userName,
        string displayName,
        RoleId roleId,
        CompanyScope companyScope)
    {
        Id = id;
        OfficeId = officeId;
        UserName = userName;
        DisplayName = displayName;
        RoleId = roleId;
        CompanyScope = companyScope;
        Status = UserStatus.Active;
        MustChangePassword = true;
    }

    public UserId Id { get; }

    public OfficeId OfficeId { get; }

    public string UserName { get; }

    public string DisplayName { get; }

    public RoleId RoleId { get; private set; }

    public CompanyScope CompanyScope { get; private set; }

    public UserStatus Status { get; private set; }

    public bool MustChangePassword { get; private set; }

    /// <summary>Nulo enquanto não houver senha; nesse estado o usuário não autentica.</summary>
    public string? PasswordHash { get; private set; }

    public int FailedLoginCount { get; private set; }

    public DateTimeOffset? LockedUntil { get; private set; }

    public static Result<User> Create(
        OfficeId officeId,
        string userName,
        string displayName,
        Role role,
        CompanyScope scope)
    {
        if (officeId.Value == Guid.Empty)
        {
            return Failure("user.office_id.empty", "User requires a valid office.");
        }

        if (role is null)
        {
            return Failure("user.role.required", "User requires a role.");
        }

        if (!CanUse(role, officeId))
        {
            return Result.Failure<User>(RoleFromAnotherOffice());
        }

        var normalizedUserName = userName?.ToLowerInvariant();
        if (normalizedUserName is null
            || normalizedUserName.Length is < 3 or > 64
            || normalizedUserName.Any(char.IsWhiteSpace)
            || HasInvisibleCharacter(normalizedUserName))
        {
            return Failure(
                "user.user_name.invalid",
                "User name must contain 3 to 64 visible characters without whitespace.");
        }

        var normalizedDisplayName = displayName?.Trim();
        if (string.IsNullOrEmpty(normalizedDisplayName))
        {
            return Failure("user.display_name.empty", "Display name cannot be empty.");
        }

        if (normalizedDisplayName.Any(char.IsControl))
        {
            return Failure("user.display_name.invalid", "Display name cannot contain control characters.");
        }

        if (normalizedDisplayName.EnumerateRunes().Count() > MaxDisplayNameLength)
        {
            return Failure(
                "user.display_name.too_long",
                $"Display name cannot exceed {MaxDisplayNameLength} characters.");
        }

        if (scope is null)
        {
            return Failure("user.company_scope.required", "Company scope is required.");
        }

        return Result.Success(new User(
            UserId.New(),
            officeId,
            normalizedUserName,
            normalizedDisplayName,
            role.Id,
            scope));
    }

    public Result RegisterFailedLogin(DateTimeOffset now, LockoutPolicy policy)
    {
        if (Status == UserStatus.Deactivated)
        {
            return DeactivatedUser();
        }

        var utcNow = now.ToUniversalTime();
        if (Status == UserStatus.Locked && LockedUntil > utcNow)
        {
            return ActiveLock();
        }

        if (Status == UserStatus.Locked)
        {
            Status = UserStatus.Active;
            LockedUntil = null;
            FailedLoginCount = 0;
        }

        FailedLoginCount++;
        if (FailedLoginCount >= policy.MaxFailedAttempts)
        {
            Status = UserStatus.Locked;
            LockedUntil = utcNow.Add(policy.Duration);
        }

        return Result.Success();
    }

    public Result RegisterSuccessfulLogin(DateTimeOffset now)
    {
        if (Status == UserStatus.Deactivated)
        {
            return DeactivatedUser();
        }

        var utcNow = now.ToUniversalTime();
        if (Status == UserStatus.Locked && LockedUntil > utcNow)
        {
            return ActiveLock();
        }

        Status = UserStatus.Active;
        FailedLoginCount = 0;
        LockedUntil = null;
        return Result.Success();
    }

    public bool CanAuthenticate(DateTimeOffset now) => Status switch
    {
        UserStatus.Deactivated => false,
        UserStatus.Locked => LockedUntil <= now.ToUniversalTime(),
        _ => true
    };

    public Result Unlock()
    {
        if (Status != UserStatus.Locked)
        {
            return Result.Failure(new Error("user.not_locked", "Only a locked user can be unlocked."));
        }

        Status = UserStatus.Active;
        FailedLoginCount = 0;
        LockedUntil = null;
        return Result.Success();
    }

    public Result Deactivate()
    {
        if (Status == UserStatus.Deactivated)
        {
            return DeactivatedUser();
        }

        Status = UserStatus.Deactivated;
        FailedLoginCount = 0;
        LockedUntil = null;
        return Result.Success();
    }

    public Result Reactivate()
    {
        if (Status != UserStatus.Deactivated)
        {
            return Result.Failure(new Error("user.not_deactivated", "Only a deactivated user can be reactivated."));
        }

        Status = UserStatus.Active;
        return Result.Success();
    }

    public Result AssignRole(Role role)
    {
        if (Status == UserStatus.Deactivated)
        {
            return DeactivatedUser();
        }

        if (role is null)
        {
            return Result.Failure(new Error("user.role.required", "User requires a role."));
        }

        if (!CanUse(role, OfficeId))
        {
            return Result.Failure(RoleFromAnotherOffice());
        }

        RoleId = role.Id;
        return Result.Success();
    }

    public Result ChangeScope(CompanyScope scope)
    {
        if (Status == UserStatus.Deactivated)
        {
            return DeactivatedUser();
        }

        if (scope is null)
        {
            return Result.Failure(new Error("user.company_scope.required", "Company scope is required."));
        }

        CompanyScope = scope;
        return Result.Success();
    }

    /// <summary>
    /// Só para o primeiro acesso: nunca substitui senha existente e mantém a troca obrigatória.
    /// </summary>
    public Result SetInitialPassword(string passwordHash)
    {
        if (PasswordHash is not null)
        {
            return Result.Failure(new Error("user.password.already_set", "User already has a password."));
        }

        return StorePassword(passwordHash, mustChange: true);
    }

    /// <summary>Quem chama deve revogar as sessões do usuário na mesma gravação.</summary>
    public Result ChangePassword(string passwordHash) => StorePassword(passwordHash, mustChange: false);

    /// <summary>
    /// Senha provisória definida por um administrador: exige troca e desfaz o bloqueio. Quem chama deve
    /// revogar as sessões do usuário na mesma gravação.
    /// </summary>
    public Result ResetPassword(string passwordHash)
    {
        var stored = StorePassword(passwordHash, mustChange: true);
        if (stored.IsSuccess)
        {
            Status = UserStatus.Active;
            FailedLoginCount = 0;
            LockedUntil = null;
        }

        return stored;
    }

    private Result StorePassword(string passwordHash, bool mustChange)
    {
        if (Status == UserStatus.Deactivated)
        {
            return DeactivatedUser();
        }

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            return Result.Failure(new Error("user.password_hash.empty", "Password hash is required."));
        }

        PasswordHash = passwordHash;
        MustChangePassword = mustChange;
        return Result.Success();
    }

    // Logins que se leem iguais não podem ser contas diferentes.
    private static bool HasInvisibleCharacter(string value)
    {
        for (var index = 0; index < value.Length;)
        {
            // Falha em surrogate solto, que também é recusado.
            if (!Rune.TryGetRuneAt(value, index, out var rune)
                || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                || IsBlankButNotFormat(rune.Value))
            {
                return true;
            }

            index += rune.Utf16SequenceLength;
        }

        return false;
    }

    // Ignoráveis por padrão no Unicode (e o braille em branco) que não são da categoria Format.
    private static bool IsBlankButNotFormat(int codePoint) => codePoint is
        0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFFA0
        or >= 0x180B and <= 0x180F
        or >= 0xFE00 and <= 0xFE0F
        or >= 0xE0000 and <= 0xE0FFF;

    private static bool CanUse(Role role, OfficeId officeId) => role.IsSystem || role.OfficeId == officeId;

    private static Error RoleFromAnotherOffice() =>
        new("user.role.other_office", "Role belongs to another office.");

    private static Result<User> Failure(string code, string message) =>
        Result.Failure<User>(new Error(code, message));

    private static Result DeactivatedUser() =>
        Result.Failure(new Error("user.deactivated", "Deactivated user cannot perform this operation."));

    private static Result ActiveLock() =>
        Result.Failure(new Error("user.locked", "User lockout is still active."));
}
