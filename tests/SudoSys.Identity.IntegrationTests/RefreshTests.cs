using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

[Collection(PostgreSqlFixtureGroup.Name)]
public sealed class RefreshTests(PostgreSqlFixture database)
{
    [Fact]
    public async Task RotationReplacesTheTokenAndRenewsOnlyTheIdleLimit()
    {
        var (auth, first) = await SignInAsync();
        var openedAt = auth.Time.Now;
        auth.Time.Now = openedAt.AddHours(1);

        var second = (await auth.RefreshAsync(first.RefreshToken)).Value;

        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        Assert.Equal(first.SessionId, second.SessionId);
        Assert.Equal(first.UserId, second.UserId);
        var session = Assert.Single(await auth.SessionsAsync());
        Assert.Equal(openedAt.AddHours(9), session.IdleExpiresAt);
        Assert.Equal(openedAt.AddDays(30), session.AbsoluteExpiresAt);
        Assert.True((await auth.RefreshAsync(second.RefreshToken)).IsSuccess);
        var dump = await auth.DumpDatabaseAsync();
        Assert.DoesNotContain(second.RefreshToken.Split('.')[1], dump, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReusingAConsumedTokenRevokesTheWholeSession()
    {
        var (auth, first) = await SignInAsync();
        var second = (await auth.RefreshAsync(first.RefreshToken)).Value;

        var reuse = await auth.RefreshAsync(first.RefreshToken);

        Assert.Equal("auth.invalid_refresh_token", reuse.Error.Code);
        var session = Assert.Single(await auth.SessionsAsync());
        Assert.Equal(SessionRevocationReason.RefreshTokenReused, session.RevokeReason);
        Assert.Single(await auth.EventsAsync(), access => access.Type == AccessEventType.RefreshTokenReused);
        Assert.True((await auth.RefreshAsync(second.RefreshToken)).IsFailure);
    }

    [Fact]
    public async Task OfTwoParallelRefreshesOneWinsAndTheSessionEndsRevoked()
    {
        var gate = new SwitchableSaveInterceptor();
        var auth = new AuthenticationHarness(database, gate);
        var user = await auth.AddUserAsync();
        var first = (await auth.LoginAsync(user.Id)).Value.Tokens!;
        gate.HoldUntil(2);

        var results = await Task.WhenAll(auth.RefreshAsync(first.RefreshToken), auth.RefreshAsync(first.RefreshToken));

        var winner = Assert.Single(results, result => result.IsSuccess).Value;
        Assert.Equal(SessionRevocationReason.RefreshTokenReused, Assert.Single(await auth.SessionsAsync()).RevokeReason);
        Assert.True((await auth.RefreshAsync(winner.RefreshToken)).IsFailure);
    }

    [Fact]
    public async Task LogoutBetweenReadAndSaveWinsOverTheRefresh()
    {
        var gate = new SwitchableSaveInterceptor();
        var auth = new AuthenticationHarness(database, gate);
        var user = await auth.AddUserAsync();
        var first = (await auth.LoginAsync(user.Id)).Value.Tokens!;
        gate.BeforeNextSave = async () => Assert.True((await auth.LogoutAsync(first.RefreshToken)).IsSuccess);

        var result = await auth.RefreshAsync(first.RefreshToken);

        Assert.True(result.IsFailure);
        Assert.Equal(SessionRevocationReason.Logout, Assert.Single(await auth.SessionsAsync()).RevokeReason);
    }

    [Fact]
    public async Task RotationFinishedAfterTheTokenWasReadCountsAsReuse()
    {
        var reader = new AfterTokenReadInterceptor();
        var auth = new AuthenticationHarness(database, reader);
        var user = await auth.AddUserAsync();
        var first = (await auth.LoginAsync(user.Id)).Value.Tokens!;
        reader.Next = async () => Assert.True((await auth.RefreshAsync(first.RefreshToken)).IsSuccess);

        var result = await auth.RefreshAsync(first.RefreshToken);

        Assert.True(result.IsFailure);
        Assert.Equal(SessionRevocationReason.RefreshTokenReused, Assert.Single(await auth.SessionsAsync()).RevokeReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevocationIsNotLostToRotationsBetweenReadAndWrite(bool logout)
    {
        var reads = new AfterSessionReadInterceptor();
        var auth = new AuthenticationHarness(database, reads);
        var user = await auth.AddUserAsync();
        var first = (await auth.LoginAsync(user.Id)).Value.Tokens!;
        var latest = (await auth.RefreshAsync(first.RefreshToken)).Value;
        reads.Always = async () =>
        {
            var next = await auth.RefreshAsync(latest.RefreshToken);
            latest = next.IsSuccess ? next.Value : latest;
        };

        if (logout)
        {
            Assert.True((await auth.LogoutAsync(latest.RefreshToken)).IsSuccess);
        }
        else
        {
            Assert.True((await auth.RefreshAsync(first.RefreshToken)).IsFailure);
        }

        reads.Always = null;
        Assert.NotNull(Assert.Single(await auth.SessionsAsync()).RevokedAt);
        Assert.True((await auth.RefreshAsync(latest.RefreshToken)).IsFailure);
    }

    [Fact]
    public async Task ConsumedTokenOfARevokedSessionIsNotReportedAgain()
    {
        var (auth, first) = await SignInAsync();
        var second = (await auth.RefreshAsync(first.RefreshToken)).Value;
        await auth.LogoutAsync(second.RefreshToken);

        Assert.True((await auth.RefreshAsync(first.RefreshToken)).IsFailure);
        Assert.True((await auth.LogoutAsync(first.RefreshToken)).IsSuccess);

        Assert.DoesNotContain(await auth.EventsAsync(), access => access.Type == AccessEventType.RefreshTokenReused);
        Assert.Equal(SessionRevocationReason.Logout, Assert.Single(await auth.SessionsAsync()).RevokeReason);
    }

    [Fact]
    public async Task IdlesOutExactlyAfterEightHours()
    {
        var (auth, first) = await SignInAsync();
        var openedAt = auth.Time.Now;

        auth.Time.Now = openedAt.AddHours(8).AddSeconds(-1);
        var second = (await auth.RefreshAsync(first.RefreshToken)).Value;
        auth.Time.Now = auth.Time.Now.AddHours(8);

        Assert.True((await auth.RefreshAsync(second.RefreshToken)).IsFailure);
    }

    [Fact]
    public async Task EndsExactlyThirtyDaysAfterLoginHoweverActive()
    {
        var (auth, tokens) = await SignInAsync();
        var end = auth.Time.Now.AddDays(30);
        while (auth.Time.Now.AddHours(7) < end)
        {
            auth.Time.Now = auth.Time.Now.AddHours(7);
            tokens = (await auth.RefreshAsync(tokens.RefreshToken)).Value;
        }

        auth.Time.Now = end.AddSeconds(-1);
        tokens = (await auth.RefreshAsync(tokens.RefreshToken)).Value;
        Assert.Equal(end, Assert.Single(await auth.SessionsAsync()).IdleExpiresAt);

        auth.Time.Now = end;
        Assert.True((await auth.RefreshAsync(tokens.RefreshToken)).IsFailure);
    }

    [Fact]
    public async Task TokenMovedToAnotherOfficeOrMalformedIsRefused()
    {
        var (auth, first) = await SignInAsync();
        var (other, _) = await SignInAsync();
        var secret = first.RefreshToken.Split('.')[1];

        foreach (var token in new[]
        {
            $"{other.OfficeId.Value:N}.{secret}",
            $"{Guid.Empty:N}.{secret}",
            secret,
            first.RefreshToken + "x",
            first.RefreshToken.ToUpperInvariant(),
            string.Empty,
            null!,
        })
        {
            Assert.Equal("auth.invalid_refresh_token", (await auth.RefreshAsync(token)).Error.Code);
            Assert.True((await auth.LogoutAsync(token)).IsSuccess);
        }

        Assert.True((await auth.RefreshAsync(first.RefreshToken)).IsSuccess);
    }

    [Fact]
    public async Task DeactivatedUserLosesTheSession()
    {
        var (auth, first) = await SignInAsync();
        await auth.ChangeUserAsync(first.UserId, user => user.Deactivate());

        Assert.True((await auth.RefreshAsync(first.RefreshToken)).IsFailure);

        Assert.Equal(SessionRevocationReason.UserNotEligible, Assert.Single(await auth.SessionsAsync()).RevokeReason);
        Assert.Single(await auth.EventsAsync(), access => access.Type == AccessEventType.SessionRevokedUserNotEligible);
    }

    [Fact]
    public async Task LockoutByFailuresKeepsOpenSessions()
    {
        var (auth, first) = await SignInAsync();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await auth.LoginAsync(first.UserId, "senha-errada-123");
        }

        Assert.Equal(UserStatus.Locked, (await auth.UserAsync(first.UserId)).Status);
        Assert.True((await auth.RefreshAsync(first.RefreshToken)).IsSuccess);
    }

    [Fact]
    public async Task LogoutRevokesOnceAndCanBeRepeated()
    {
        var (auth, first) = await SignInAsync();

        Assert.True((await auth.LogoutAsync(first.RefreshToken)).IsSuccess);
        Assert.True((await auth.LogoutAsync(first.RefreshToken)).IsSuccess);

        Assert.Equal(SessionRevocationReason.Logout, Assert.Single(await auth.SessionsAsync()).RevokeReason);
        Assert.Single(await auth.EventsAsync(), access => access.Type == AccessEventType.LoggedOut);
        Assert.True((await auth.RefreshAsync(first.RefreshToken)).IsFailure);
    }

    [Fact]
    public async Task FailureToSaveReturnsNoTokenAndKeepsTheOldOneUsable()
    {
        var gate = new SwitchableSaveInterceptor();
        var auth = new AuthenticationHarness(database, gate);
        var user = await auth.AddUserAsync();
        var first = (await auth.LoginAsync(user.Id)).Value.Tokens!;

        gate.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => auth.RefreshAsync(first.RefreshToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => auth.LogoutAsync(first.RefreshToken));
        gate.Fail = false;

        Assert.True((await auth.RefreshAsync(first.RefreshToken)).IsSuccess);
    }

    private async Task<(AuthenticationHarness, SessionTokens)> SignInAsync()
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();
        return (auth, (await auth.LoginAsync(user.Id)).Value.Tokens!);
    }
}
