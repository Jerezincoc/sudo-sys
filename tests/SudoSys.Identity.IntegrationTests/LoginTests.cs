using Microsoft.EntityFrameworkCore;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

[Collection(PostgreSqlFixtureGroup.Name)]
public sealed class LoginTests(PostgreSqlFixture database)
{
    private const string Wrong = "senha-errada-123";

    [Fact]
    public async Task SuccessCreatesSessionTokenAndEventWithoutStoringSecrets()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();

        var outcome = (await auth.LoginAsync(user.Id)).Value;

        Assert.False(outcome.PasswordChangeRequired);
        var tokens = outcome.Tokens!;
        Assert.Equal(user.Id, tokens.UserId);
        var session = Assert.Single(await auth.SessionsAsync());
        Assert.Equal(tokens.SessionId, session.Id);
        Assert.Equal(auth.Time.Now.AddHours(8), session.IdleExpiresAt);
        Assert.Equal(auth.Time.Now.AddDays(30), session.AbsoluteExpiresAt);
        var access = Assert.Single(await auth.EventsAsync());
        Assert.Equal(AccessEventType.LoginSucceeded, access.Type);
        Assert.Equal(session.Id, access.SessionId);

        var parts = tokens.RefreshToken.Split('.');
        Assert.Equal(auth.OfficeId.Value.ToString("N"), parts[0]);
        Assert.Equal(43, parts[1].Length);
        var dump = await auth.DumpDatabaseAsync();
        Assert.DoesNotContain(AuthenticationHarness.Password, dump, StringComparison.Ordinal);
        Assert.DoesNotContain(parts[1], dump, StringComparison.Ordinal);
        Assert.DoesNotContain(tokens.RefreshToken, tokens.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryDenialReturnsTheSameErrorAndAlwaysVerifiesAHash()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();
        var noPassword = await auth.AddUserAsync(withPassword: false);
        var deactivated = await auth.AddUserAsync();
        await auth.ChangeUserAsync(deactivated.Id, loaded => loaded.Deactivate());

        var results = new[]
        {
            await auth.LoginAsync(UserId.New()),
            await auth.LoginAsync(noPassword.Id),
            await auth.LoginAsync(noPassword.Id, string.Empty),
            await auth.LoginAsync(deactivated.Id),
            await auth.LoginAsync(user.Id, Wrong),
        };

        Assert.All(results, result => Assert.Equal("auth.invalid_credentials", result.Error.Code));
        Assert.Single(results.Select(result => result.Error).Distinct());
        Assert.Equal(results.Length, auth.Hasher.Verifications);
        Assert.Empty(await auth.SessionsAsync());
        var events = await auth.EventsAsync();
        Assert.Equal(results.Length, events.Count(access => access.Type == AccessEventType.LoginFailed));
        Assert.Contains(events, access => access.UserId is null);
    }

    [Fact]
    public async Task UserOfAnotherOfficeIsDenied()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();

        var result = await auth.Service.LoginAsync(
            OfficeId.New(), user.Id, AuthenticationHarness.Password, Guid.NewGuid(), CancellationToken.None);

        Assert.Equal("auth.invalid_credentials", result.Error.Code);
        Assert.Empty(await auth.SessionsAsync());
    }

    [Fact]
    public async Task LocksOnTheFifthFailureForExactlyFifteenMinutes()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await auth.LoginAsync(user.Id, Wrong);
        }

        var lockedAt = auth.Time.Now;
        Assert.Single(await auth.EventsAsync(), access => access.Type == AccessEventType.AccountLocked);

        auth.Time.Now = lockedAt.AddMinutes(15).AddSeconds(-1);
        Assert.True((await auth.LoginAsync(user.Id)).IsFailure);
        Assert.True((await auth.LoginAsync(user.Id, Wrong)).IsFailure);
        Assert.Equal(lockedAt.AddMinutes(15), (await auth.UserAsync(user.Id)).LockedUntil);

        auth.Time.Now = lockedAt.AddMinutes(15);
        Assert.True((await auth.LoginAsync(user.Id)).IsSuccess);
        Assert.Equal(0, (await auth.UserAsync(user.Id)).FailedLoginCount);
    }

    [Fact]
    public async Task TenParallelFailuresLockWithoutLosingTheCount()
    {
        const int Attempts = 10;
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();
        using var allRead = new Barrier(Attempts);
        auth.Hasher.OnVerify = count =>
        {
            if (count <= Attempts)
            {
                Assert.True(allRead.SignalAndWait(TimeSpan.FromSeconds(60)));
            }
        };

        var results = await Task.WhenAll(Enumerable.Range(0, Attempts)
            .Select(_ => Task.Factory.StartNew(
                () => auth.LoginAsync(user.Id, Wrong), TaskCreationOptions.LongRunning).Unwrap()));

        Assert.All(results, result => Assert.True(result.IsFailure));
        var final = await auth.UserAsync(user.Id);
        Assert.Equal(UserStatus.Locked, final.Status);
        Assert.Equal(5, final.FailedLoginCount);
        var events = await auth.EventsAsync();
        Assert.Equal(Attempts, events.Count(access => access.Type == AccessEventType.LoginFailed));
        Assert.Single(events, access => access.Type == AccessEventType.AccountLocked);
    }

    [Fact]
    public async Task StaleSuccessDoesNotBeatALockThatHappenedMeanwhile()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();
        auth.Hasher.OnVerify = count =>
        {
            if (count == 1)
            {
                Run(() => auth.ChangeUserAsync(user.Id, loaded =>
                    loaded.RegisterFailedLogin(auth.Time.Now, new LockoutPolicy(1))));
            }
        };

        var result = await auth.LoginAsync(user.Id);

        Assert.Equal("auth.invalid_credentials", result.Error.Code);
        Assert.Empty(await auth.SessionsAsync());
        Assert.DoesNotContain(await auth.EventsAsync(), access => access.Type == AccessEventType.LoginSucceeded);
        Assert.Equal(UserStatus.Locked, (await auth.UserAsync(user.Id)).Status);
    }

    [Fact]
    public async Task StaleSuccessDoesNotSurviveAPasswordChange()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();
        var newHash = auth.Hasher.Hash("outra-senha-nova-1");
        auth.Hasher.OnVerify = count =>
        {
            if (count == 1)
            {
                Run(() => auth.ChangeUserAsync(user.Id, loaded => loaded.ChangePassword(newHash)));
            }
        };

        var result = await auth.LoginAsync(user.Id);

        Assert.Equal("auth.invalid_credentials", result.Error.Code);
        Assert.Equal(2, auth.Hasher.Verifications);
        Assert.Empty(await auth.SessionsAsync());
    }

    [Fact]
    public async Task RequiredPasswordChangeCreatesNoSession()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync(mustChange: true);

        var outcome = (await auth.LoginAsync(user.Id)).Value;

        Assert.True(outcome.PasswordChangeRequired);
        Assert.Null(outcome.Tokens);
        Assert.Empty(await auth.SessionsAsync());
        Assert.Equal(AccessEventType.LoginRequiresPasswordChange, Assert.Single(await auth.EventsAsync()).Type);
        Assert.Equal("auth.invalid_credentials", (await auth.LoginAsync(user.Id, Wrong)).Error.Code);
    }

    [Fact]
    public async Task FailureToSaveReturnsNoToken()
    {
        var auth = new AuthenticationHarness(database, new FailingSaveInterceptor());
        var user = await auth.AddUserAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => auth.LoginAsync(user.Id));

        Assert.Empty(await auth.SessionsAsync());
    }

    [Fact]
    public async Task EndlessConflictsAreDeniedAfterOneAttemptMoreThanTheLockLimit()
    {
        var conflicts = new AlwaysConflictingSaveInterceptor();
        var auth = new AuthenticationHarness(database, conflicts);
        var user = await auth.AddUserAsync();

        var result = await auth.LoginAsync(user.Id);

        Assert.Equal("auth.invalid_credentials", result.Error.Code);
        Assert.Equal(6, conflicts.Attempts);
    }

    private static void Run(Func<Task> action) => Task.Run(action).GetAwaiter().GetResult();
}
