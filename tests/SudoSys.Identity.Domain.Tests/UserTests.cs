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
    public void ActiveUserCanChangeRoleAndScopeAndCompletePasswordChange()
    {
        var user = CreateUser();
        var role = NewRole(user.OfficeId);
        var scope = CompanyScope.Specific([CompanyId.New()]).Value;

        Assert.True(user.AssignRole(role).IsSuccess);
        Assert.True(user.ChangeScope(scope).IsSuccess);
        Assert.True(user.CompletePasswordChange().IsSuccess);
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

    private static Role NewRole(OfficeId officeId) => Role.CreateCustom(officeId, "Operators", []).Value;

    private static Result<User> CreateUserWith(string userName, string displayName)
    {
        var officeId = OfficeId.New();
        return User.Create(officeId, userName, displayName, NewRole(officeId), CompanyScope.All());
    }

    private static User CreateUser(string userName = "john") => CreateUserWith(userName, "John Doe").Value;
}
