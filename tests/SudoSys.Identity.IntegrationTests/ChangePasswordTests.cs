using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

[Collection(PostgreSqlFixtureGroup.Name)]
public sealed class ChangePasswordTests(PostgreSqlFixture database)
{
    private const string NewPassword = "senha-nova-456789";
    private const string Wrong = "senha-errada-123";

    [Fact]
    public async Task ReplacesTheHashAndRevokesEverySession()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();
        var first = (await auth.LoginAsync(user.Id)).Value.Tokens!;
        var second = (await auth.LoginAsync(user.Id)).Value.Tokens!;

        Assert.True((await auth.ChangePasswordAsync(user.Id, NewPassword)).IsSuccess);

        Assert.All(await auth.SessionsAsync(), session =>
            Assert.Equal(SessionRevocationReason.PasswordChanged, session.RevokeReason));
        Assert.True((await auth.RefreshAsync(first.RefreshToken)).IsFailure);
        Assert.True((await auth.RefreshAsync(second.RefreshToken)).IsFailure);
        Assert.Single(await auth.EventsAsync(), access => access.Type == AccessEventType.PasswordChanged);
        Assert.True((await auth.LoginAsync(user.Id)).IsFailure);
        Assert.True((await auth.LoginAsync(user.Id, NewPassword)).IsSuccess);
        var dump = await auth.DumpDatabaseAsync();
        Assert.DoesNotContain(NewPassword, dump, StringComparison.Ordinal);
        Assert.DoesNotContain(AuthenticationHarness.Password, dump, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InitialChangeAllowsTheFirstSession()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync(mustChange: true);

        Assert.True((await auth.ChangePasswordAsync(user.Id, NewPassword)).IsSuccess);

        var outcome = (await auth.LoginAsync(user.Id, NewPassword)).Value;
        Assert.False(outcome.PasswordChangeRequired);
        Assert.NotNull(outcome.Tokens);
    }

    [Fact]
    public async Task WrongCurrentPasswordCountsTowardsTheLock()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var failed = await auth.ChangePasswordAsync(user.Id, NewPassword, Wrong);
            Assert.Equal("auth.invalid_credentials", failed.Error.Code);
        }

        Assert.Equal(UserStatus.Locked, (await auth.UserAsync(user.Id)).Status);
        Assert.True((await auth.ChangePasswordAsync(user.Id, NewPassword)).IsFailure);
        var events = await auth.EventsAsync();
        Assert.Equal(6, events.Count(access => access.Type == AccessEventType.PasswordChangeFailed));
        Assert.Single(events, access => access.Type == AccessEventType.AccountLocked);
    }

    [Theory]
    [InlineData(null, "auth.password_too_short")]
    [InlineData("onze-chars1", "auth.password_too_short")]
    [InlineData(AuthenticationHarness.Password, "auth.password_unchanged")]
    public async Task RejectsAnUnacceptableNewPassword(string? password, string code)
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync(mustChange: true);

        var result = await auth.ChangePasswordAsync(user.Id, password!);

        Assert.Equal(code, result.Error.Code);
        Assert.Equal(user.PasswordHash, (await auth.UserAsync(user.Id)).PasswordHash);
    }

    [Fact]
    public async Task AcceptsExactlyTwelveCharactersWithoutCompositionRules()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();

        Assert.True((await auth.ChangePasswordAsync(user.Id, "aaaaaaaaaaaa")).IsSuccess);
    }

    [Fact]
    public async Task UnknownDeactivatedOrPasswordlessUsersAreDeniedAlike()
    {
        var auth = new AuthenticationHarness(database);
        var passwordless = await auth.AddUserAsync(withPassword: false);
        var deactivated = await auth.AddUserAsync();
        await auth.ChangeUserAsync(deactivated.Id, user => user.Deactivate());

        foreach (var id in new[] { UserId.New(), passwordless.Id, deactivated.Id })
        {
            Assert.Equal("auth.invalid_credentials", (await auth.ChangePasswordAsync(id, NewPassword)).Error.Code);
        }

        Assert.Null((await auth.UserAsync(passwordless.Id)).PasswordHash);
    }

    [Fact]
    public async Task LoginWithAStaleReadCreatesNoSessionAfterTheChange()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();
        auth.Hasher.OnVerify = count =>
        {
            if (count == 1)
            {
                Assert.True(Run(() => auth.ChangePasswordAsync(user.Id, NewPassword)).IsSuccess);
            }
        };

        var result = await auth.LoginAsync(user.Id);

        Assert.Equal("auth.invalid_credentials", result.Error.Code);
        Assert.Empty(await auth.SessionsAsync());
    }

    // O gancho roda na gravação da troca, portanto depois de o usuário ter sido lido.
    [Fact]
    public async Task SessionOpenedBetweenReadAndSaveIsRevokedToo()
    {
        var gate = new SwitchableSaveInterceptor();
        var auth = new AuthenticationHarness(database, gate);
        var user = await auth.AddUserAsync();
        SessionTokens? concurrent = null;
        gate.BeforeNextSave = async () => concurrent = (await auth.LoginAsync(user.Id)).Value.Tokens;

        Assert.True((await auth.ChangePasswordAsync(user.Id, NewPassword)).IsSuccess);

        Assert.Equal(SessionRevocationReason.PasswordChanged, Assert.Single(await auth.SessionsAsync()).RevokeReason);
        Assert.True((await auth.RefreshAsync(concurrent!.RefreshToken)).IsFailure);
    }

    [Fact]
    public async Task TokenRotatedBetweenReadAndSaveIsRevokedToo()
    {
        var gate = new SwitchableSaveInterceptor();
        var auth = new AuthenticationHarness(database, gate);
        var user = await auth.AddUserAsync();
        var first = (await auth.LoginAsync(user.Id)).Value.Tokens!;
        SessionTokens? rotated = null;
        gate.BeforeNextSave = async () => rotated = (await auth.RefreshAsync(first.RefreshToken)).Value;

        Assert.True((await auth.ChangePasswordAsync(user.Id, NewPassword)).IsSuccess);

        Assert.Equal(SessionRevocationReason.PasswordChanged, Assert.Single(await auth.SessionsAsync()).RevokeReason);
        Assert.True((await auth.RefreshAsync(rotated!.RefreshToken)).IsFailure);
    }

    [Fact]
    public async Task RotationInEveryAttemptCannotBlockTheChange()
    {
        var gate = new SwitchableSaveInterceptor();
        var auth = new AuthenticationHarness(database, gate);
        var user = await auth.AddUserAsync();
        var latest = (await auth.LoginAsync(user.Id)).Value.Tokens!;
        async Task RotateAsync()
        {
            latest = (await auth.RefreshAsync(latest.RefreshToken)).Value;
            gate.BeforeNextSave = RotateAsync;
        }

        gate.BeforeNextSave = RotateAsync;

        var result = await auth.ChangePasswordAsync(user.Id, NewPassword);

        gate.BeforeNextSave = null;
        Assert.True(result.IsSuccess);
        Assert.Equal(SessionRevocationReason.PasswordChanged, Assert.Single(await auth.SessionsAsync()).RevokeReason);
        Assert.True((await auth.RefreshAsync(latest.RefreshToken)).IsFailure);
    }

    [Fact]
    public async Task LockBetweenReadAndSaveDeniesTheChangeAndKeepsSessions()
    {
        var gate = new SwitchableSaveInterceptor();
        var auth = new AuthenticationHarness(database, gate);
        var user = await auth.AddUserAsync();
        await auth.LoginAsync(user.Id);
        gate.BeforeNextSave = () => auth.ChangeUserAsync(user.Id, loaded =>
            loaded.RegisterFailedLogin(auth.Time.Now, new LockoutPolicy(1)));

        var result = await auth.ChangePasswordAsync(user.Id, NewPassword);

        Assert.True(result.IsFailure);
        Assert.Equal(user.PasswordHash, (await auth.UserAsync(user.Id)).PasswordHash);
        Assert.Null(Assert.Single(await auth.SessionsAsync()).RevokedAt);
    }

    [Fact]
    public async Task FailureToRevokeSessionsUndoesTheNewPassword()
    {
        var auth = new AuthenticationHarness(database, new FailingSessionUpdateInterceptor());
        var user = await auth.AddUserAsync();
        await auth.LoginAsync(user.Id);

        await Assert.ThrowsAnyAsync<Exception>(() => auth.ChangePasswordAsync(user.Id, NewPassword));

        Assert.Equal(user.PasswordHash, (await auth.UserAsync(user.Id)).PasswordHash);
        Assert.Null(Assert.Single(await auth.SessionsAsync()).RevokedAt);
        Assert.DoesNotContain(await auth.EventsAsync(), access => access.Type == AccessEventType.PasswordChanged);
    }

    [Fact]
    public async Task FailureToSaveKeepsPasswordAndSessions()
    {
        var gate = new SwitchableSaveInterceptor();
        var auth = new AuthenticationHarness(database, gate);
        var user = await auth.AddUserAsync();
        await auth.LoginAsync(user.Id);

        gate.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => auth.ChangePasswordAsync(user.Id, NewPassword));
        gate.Fail = false;

        Assert.Equal(user.PasswordHash, (await auth.UserAsync(user.Id)).PasswordHash);
        Assert.Null(Assert.Single(await auth.SessionsAsync()).RevokedAt);
    }

    private static T Run<T>(Func<Task<T>> action) => Task.Run(action).GetAwaiter().GetResult();
}
