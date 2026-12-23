using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Domain.Tests;

public class SessionTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Idle = TimeSpan.FromHours(8);
    private static readonly TimeSpan Absolute = TimeSpan.FromDays(30);

    [Fact]
    public void ExpiresExactlyAtTheIdleLimit()
    {
        var session = Open();

        Assert.True(session.IsActive(Start + Idle - TimeSpan.FromSeconds(1)));
        Assert.False(session.IsActive(Start + Idle));
    }

    [Fact]
    public void ExtensionNeverPassesTheAbsoluteLimit()
    {
        var session = Open();

        session.Extend(Start + Absolute - TimeSpan.FromHours(1), Idle);

        Assert.Equal(Start + Absolute, session.IdleExpiresAt);
        Assert.Equal(Start + Absolute, session.AbsoluteExpiresAt);
        Assert.False(session.IsActive(Start + Absolute));
    }

    [Fact]
    public void RevokedSessionIsInactiveAndKeepsTheFirstReason()
    {
        var session = Open();

        session.Revoke(Start, SessionRevocationReason.Logout);
        session.Revoke(Start.AddHours(1), SessionRevocationReason.PasswordChanged);

        Assert.False(session.IsActive(Start));
        Assert.Equal(Start, session.RevokedAt);
        Assert.Equal(SessionRevocationReason.Logout, session.RevokeReason);
    }

    private static Session Open() => Session.Open(OfficeId.New(), UserId.New(), Start, Idle, Absolute);
}
