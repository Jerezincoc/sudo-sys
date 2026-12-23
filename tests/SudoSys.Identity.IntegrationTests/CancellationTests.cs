using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;

namespace SudoSys.Identity.IntegrationTests;

/// <summary>Quem chama pode desistir, mas não pode impedir o registro do que já foi descoberto.</summary>
[Collection(PostgreSqlFixtureGroup.Name)]
public sealed class CancellationTests(PostgreSqlFixture database)
{
    private const string Wrong = "senha-errada-123";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task WrongPasswordIsCountedEvenIfCancelledAfterTheHash(bool change, bool withConflict)
    {
        var auth = new AuthenticationHarness(database);
        var user = await auth.AddUserAsync();
        using var caller = new CancellationTokenSource();
        auth.Hasher.OnVerify = _ =>
        {
            caller.Cancel();
            if (withConflict)
            {
                auth.Hasher.OnVerify = null;
                Task.Run(() => auth.ChangeUserAsync(user.Id, loaded =>
                    loaded.RegisterFailedLogin(auth.Time.Now, new LockoutPolicy()))).GetAwaiter().GetResult();
            }
        };

        var failed = change
            ? (await auth.Service.ChangePasswordAsync(
                auth.OfficeId, user.Id, Wrong, "senha-nova-456789", Guid.NewGuid(), caller.Token)).IsFailure
            : (await auth.Service.LoginAsync(auth.OfficeId, user.Id, Wrong, Guid.NewGuid(), caller.Token)).IsFailure;

        Assert.True(failed);
        Assert.Equal(withConflict ? 2 : 1, (await auth.UserAsync(user.Id)).FailedLoginCount);
        Assert.Single(await auth.EventsAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RevocationSurvivesCancellationBeforeTheSessionIsRead(bool logout)
    {
        var reads = new AfterSessionReadInterceptor();
        var auth = new AuthenticationHarness(database, reads);
        var tokens = await SignInAsync(auth);
        var presented = tokens;
        if (!logout)
        {
            await auth.RefreshAsync(tokens.RefreshToken);
        }

        using var caller = new CancellationTokenSource();
        reads.Always = () => caller.CancelAsync();

        if (logout)
        {
            Assert.True((await auth.Service.LogoutAsync(presented.RefreshToken, Guid.NewGuid(), caller.Token)).IsSuccess);
        }
        else
        {
            Assert.True((await auth.Service.RefreshAsync(presented.RefreshToken, Guid.NewGuid(), caller.Token)).IsFailure);
        }

        reads.Always = null;
        Assert.NotNull(Assert.Single(await auth.SessionsAsync()).RevokedAt);
    }

    [Fact]
    public async Task ReuseIsRecordedEvenIfCancelledBeforeTheWrite()
    {
        var gate = new SwitchableSaveInterceptor();
        var auth = new AuthenticationHarness(database, gate);
        var first = await SignInAsync(auth);
        await auth.RefreshAsync(first.RefreshToken);
        using var caller = new CancellationTokenSource();
        gate.BeforeNextSave = () => caller.CancelAsync();

        var result = await auth.Service.RefreshAsync(first.RefreshToken, Guid.NewGuid(), caller.Token);

        Assert.True(result.IsFailure);
        Assert.Equal(SessionRevocationReason.RefreshTokenReused, Assert.Single(await auth.SessionsAsync()).RevokeReason);
        Assert.Single(await auth.EventsAsync(), access => access.Type == AccessEventType.RefreshTokenReused);
    }

    [Fact]
    public async Task ReuseFoundByLosingARaceIsRecordedEvenIfCancelled()
    {
        var gate = new SwitchableSaveInterceptor();
        var auth = new AuthenticationHarness(database, gate);
        var first = await SignInAsync(auth);
        using var caller = new CancellationTokenSource();
        gate.BeforeNextSave = async () => Assert.True((await auth.RefreshAsync(first.RefreshToken)).IsSuccess);
        gate.OnConflict = caller.Cancel;

        var result = await auth.Service.RefreshAsync(first.RefreshToken, Guid.NewGuid(), caller.Token);

        Assert.True(result.IsFailure);
        Assert.Equal(SessionRevocationReason.RefreshTokenReused, Assert.Single(await auth.SessionsAsync()).RevokeReason);
    }

    private static async Task<SessionTokens> SignInAsync(AuthenticationHarness auth)
    {
        var user = await auth.AddUserAsync();
        return (await auth.LoginAsync(user.Id)).Value.Tokens!;
    }
}
