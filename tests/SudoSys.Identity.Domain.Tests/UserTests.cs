using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Domain.Tests;

public class UserTests
{
    [Fact]
    public void CreateNormalizesLoginAndInitializesState()
    {
        var user = CreateUser("John.Doe");

        Assert.Equal("john.doe", user.UserName);
        Assert.Equal(UserStatus.Active, user.Status);
        Assert.True(user.MustChangePassword);
        Assert.Equal(0, user.FailedLoginCount);
        Assert.Null(user.LockedUntil);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("has space")]
    public void CreateRejectsInvalidLogin(string login)
    {
        var result = CreateUserWith(login, "John Doe");

        Assert.True(result.IsFailure);
    }

    [Theory]
    [InlineData("jo\u200bhn")] // espaço de largura zero
    [InlineData("jo\u200dhn")] // zero width joiner
    [InlineData("john\ufeff")] // BOM
    [InlineData("jo\u202ehn")] // inversão de direção
    [InlineData("jo\u00adhn")] // hífen opcional
    [InlineData("jo\u0000hn")] // controle
    [InlineData("jo\u007fhn")] // controle
    [InlineData("jo\u034fhn")] // combining grapheme joiner
    [InlineData("jo\u3164hn")] // preenchimento hangul
    [InlineData("jo\u2800hn")] // braille em branco
    [InlineData("john\ufe0f")] // seletor de variação
    [InlineData("john\U000e0041")] // caractere de tag
    [InlineData("john\U000e0100")] // seletor de variação suplementar
    public void CreateRejectsInvisibleCharactersInLogin(string login)
    {
        var result = CreateUserWith(login, "John Doe");

        Assert.Equal("user.user_name.invalid", result.Error.Code);
    }

    // O xunit não transporta surrogate solto em InlineData.
    [Fact]
    public void CreateRejectsUnpairedSurrogateInLogin()
    {
        Assert.True(CreateUserWith("jo" + (char)0xD800 + "hn", "John Doe").IsFailure);
    }

    [Theory]
    [InlineData("joão.silva")]
    [InlineData("joa\u0303o")] // acento combinante
    [InlineData("maria_souza-2@escritorio.com.br")]
    [InlineData("o'brien")]
    public void CreateAcceptsVisibleCharactersInLogin(string login)
    {
        Assert.True(CreateUserWith(login, "John Doe").IsSuccess);
    }

    [Fact]
    public void CreateLimitsDisplayNameToTheColumnSizeAfterTrimming()
    {
        // Caractere fora do plano básico conta como um, igual ao varchar do PostgreSQL.
        var atLimit = string.Concat(Enumerable.Repeat("\U00020000", User.MaxDisplayNameLength));

        Assert.Equal(atLimit, CreateUserWith("john", $"  {atLimit}  ").Value.DisplayName);
        Assert.Equal(
            "user.display_name.too_long",
            CreateUserWith("john", new string('a', User.MaxDisplayNameLength + 1)).Error.Code);
    }

    [Fact]
    public void CreateRejectsLoginLongerThan64CharactersAndEmptyDisplayName()
    {
        Assert.True(CreateUserWith(new string('a', 65), "John").IsFailure);
        Assert.True(CreateUserWith("john", " ").IsFailure);
    }

    [Fact]
    public void FailedLoginsLockAtPolicyLimit()
    {
        var user = CreateUser();
        var now = new DateTimeOffset(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);
        var policy = new LockoutPolicy(2, TimeSpan.FromMinutes(10));

        Assert.True(user.RegisterFailedLogin(now, policy).IsSuccess);
        Assert.Equal(UserStatus.Active, user.Status);
        Assert.True(user.RegisterFailedLogin(now, policy).IsSuccess);
        Assert.Equal(UserStatus.Locked, user.Status);
        Assert.Equal(now.AddMinutes(10), user.LockedUntil);
    }

    [Fact]
    public void LockExpirationIsStoredInUtc()
    {
        var user = CreateUser();
        var now = new DateTimeOffset(2026, 10, 23, 9, 0, 0, TimeSpan.FromHours(-3));

        user.RegisterFailedLogin(now, new LockoutPolicy(1, TimeSpan.FromMinutes(10)));

        Assert.Equal(TimeSpan.Zero, user.LockedUntil?.Offset);
        Assert.Equal(new DateTimeOffset(2026, 10, 23, 12, 10, 0, TimeSpan.Zero), user.LockedUntil);
    }

    [Fact]
    public void SuccessfulLoginResetsFailures()
    {
        var user = CreateUser();
        var now = new DateTimeOffset(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);
        user.RegisterFailedLogin(now, new LockoutPolicy());

        Assert.True(user.RegisterSuccessfulLogin(now).IsSuccess);
        Assert.Equal(0, user.FailedLoginCount);
    }

    [Fact]
    public void SuccessfulLoginFailsWhileLockIsActive()
    {
        var user = CreateUser();
        var now = new DateTimeOffset(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);
        user.RegisterFailedLogin(now, new LockoutPolicy(1, TimeSpan.FromMinutes(10)));

        Assert.True(user.RegisterSuccessfulLogin(now.AddMinutes(9)).IsFailure);
        Assert.Equal(UserStatus.Locked, user.Status);
    }

    [Fact]
    public void SuccessfulLoginReactivatesExpiredLock()
    {
        var user = CreateUser();
        var now = new DateTimeOffset(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);
        user.RegisterFailedLogin(now, new LockoutPolicy(1, TimeSpan.FromMinutes(10)));

        Assert.True(user.RegisterSuccessfulLogin(now.AddMinutes(10)).IsSuccess);
        Assert.Equal(UserStatus.Active, user.Status);
        Assert.Null(user.LockedUntil);
        Assert.Equal(0, user.FailedLoginCount);
    }

    [Fact]
    public void CanAuthenticateReflectsStatusAndLockExpiry()
    {
        var user = CreateUser();
        var now = new DateTimeOffset(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);
        user.RegisterFailedLogin(now, new LockoutPolicy(1, TimeSpan.FromMinutes(10)));

        Assert.False(user.CanAuthenticate(now.AddMinutes(9)));
        Assert.True(user.CanAuthenticate(now.AddMinutes(10)));
        user.Deactivate();
        Assert.False(user.CanAuthenticate(now.AddMinutes(20)));
    }

    [Fact]
    public void UnlockClearsLockState()
    {
        var user = CreateUser();
        var now = new DateTimeOffset(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);
        user.RegisterFailedLogin(now, new LockoutPolicy(1, TimeSpan.FromMinutes(10)));

        Assert.True(user.Unlock().IsSuccess);
        Assert.Equal(UserStatus.Active, user.Status);
        Assert.Null(user.LockedUntil);
        Assert.Equal(0, user.FailedLoginCount);
    }

    [Fact]
    public void DeactivatedUserCanBeReactivated()
    {
        var user = CreateUser();

        Assert.True(user.Deactivate().IsSuccess);
        Assert.Equal(UserStatus.Deactivated, user.Status);
        Assert.True(user.Reactivate().IsSuccess);
        Assert.Equal(UserStatus.Active, user.Status);
    }

    [Fact]
    public void DeactivatedUserCannotChangeRoleOrScope()
    {
        var user = CreateUser();
        user.Deactivate();

        Assert.True(user.AssignRole(NewRole(user.OfficeId)).IsFailure);
        Assert.True(user.ChangeScope(CompanyScope.Specific([CompanyId.New()]).Value).IsFailure);
    }

    [Fact]
    public void ActiveUserCanChangeRoleAndScopeAndPassword()
    {
        var user = CreateUser();
        var role = NewRole(user.OfficeId);
        var scope = CompanyScope.Specific([CompanyId.New()]).Value;

        Assert.True(user.AssignRole(role).IsSuccess);
        Assert.True(user.ChangeScope(scope).IsSuccess);
        Assert.True(user.ChangePassword("hash-novo").IsSuccess);
        Assert.Equal("hash-novo", user.PasswordHash);
        Assert.Equal(role.Id, user.RoleId);
        Assert.Equal(scope, user.CompanyScope);
        Assert.False(user.MustChangePassword);
    }

    [Fact]
    public void CreateRejectsRoleFromAnotherOffice()
    {
        var result = User.Create(OfficeId.New(), "john", "John Doe", NewRole(OfficeId.New()), CompanyScope.All());

        Assert.Equal("user.role.other_office", result.Error.Code);
    }

    [Fact]
    public void AssignRoleRejectsRoleFromAnotherOfficeAndKeepsTheCurrentOne()
    {
        var user = CreateUser();
        var current = user.RoleId;

        var result = user.AssignRole(NewRole(OfficeId.New()));

        Assert.Equal("user.role.other_office", result.Error.Code);
        Assert.Equal(current, user.RoleId);
    }

    [Fact]
    public void SystemRoleIsAcceptedInAnyOffice()
    {
        var system = Role.CreateSystem("Base", []).Value;
        var user = User.Create(OfficeId.New(), "john", "John Doe", system, CompanyScope.All()).Value;

        Assert.Equal(system.Id, user.RoleId);
        Assert.True(CreateUser().AssignRole(system).IsSuccess);
    }

    [Fact]
    public void NewUserHasNoPasswordAndInitialPasswordStillRequiresChange()
    {
        var user = CreateUser();
        Assert.Null(user.PasswordHash);

        Assert.True(user.SetInitialPassword("hash").IsSuccess);

        Assert.Equal("hash", user.PasswordHash);
        Assert.True(user.MustChangePassword);
    }

    [Fact]
    public void InitialPasswordNeverReplacesAnExistingOne()
    {
        var user = CreateUser();
        user.ChangePassword("primeiro");

        Assert.Equal("user.password.already_set", user.SetInitialPassword("outro").Error.Code);
        Assert.Equal("primeiro", user.PasswordHash);
    }

    [Fact]
    public void DeactivatedUserCannotReceivePassword()
    {
        var user = CreateUser();
        user.Deactivate();

        Assert.Equal("user.deactivated", user.ChangePassword("hash").Error.Code);
        Assert.Equal("user.deactivated", user.SetInitialPassword("hash").Error.Code);
        Assert.Null(user.PasswordHash);
        Assert.True(user.MustChangePassword);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void EmptyPasswordHashIsRejected(string? hash)
    {
        var user = CreateUser();

        Assert.True(user.ChangePassword(hash!).IsFailure);
        Assert.True(user.SetInitialPassword(hash!).IsFailure);
        Assert.Null(user.PasswordHash);
        Assert.True(user.MustChangePassword);
    }

    [Fact]
    public void ResetPasswordUnlocksAndRequiresAChangeButNotForADeactivatedUser()
    {
        var user = CreateUser();
        user.RegisterFailedLogin(DateTimeOffset.UtcNow, new LockoutPolicy(1));

        Assert.True(user.ResetPassword("hash").IsSuccess);
        Assert.Equal(UserStatus.Active, user.Status);
        Assert.True(user.MustChangePassword);
        Assert.True(user.Deactivate().IsSuccess);
        Assert.Equal("user.deactivated", user.ResetPassword("outro").Error.Code);
    }

    private static Role NewRole(OfficeId officeId) => Role.CreateCustom(officeId, "Operators", []).Value;

    private static Result<User> CreateUserWith(string userName, string displayName)
    {
        var officeId = OfficeId.New();
        return User.Create(officeId, userName, displayName, NewRole(officeId), CompanyScope.All());
    }

    private static User CreateUser(string userName = "john") => CreateUserWith(userName, "John Doe").Value;

    [Fact]
    public void CreateRejectsControlCharactersInTheDisplayName()
    {
        var role = Role.CreateSystem("Sistema", []).Value;

        var result = User.Create(
            SudoSys.SharedKernel.OfficeId.New(), "master", "a\u0000b", role, CompanyScope.All());

        Assert.Equal("user.display_name.invalid", result.Error.Code);
    }
}
