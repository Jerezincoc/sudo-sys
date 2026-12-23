using Microsoft.EntityFrameworkCore;
using Npgsql;
using SudoSys.Identity.Domain;
using SudoSys.Identity.Infrastructure;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.IntegrationTests;

[Collection(PostgreSqlFixtureGroup.Name)]
public sealed class SessionPersistenceTests(PostgreSqlFixture database)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SessionTokenAndEventAreHiddenFromAnotherOffice()
    {
        var (officeId, session) = await SeedAsync();

        await using var own = database.CreateContext(new TestTenantContext(officeId));
        Assert.Single(await own.Set<Session>().ToListAsync());
        Assert.Single(await own.Set<RefreshToken>().ToListAsync());
        Assert.Equal(session.Id, Assert.Single(await own.Set<AccessEvent>().ToListAsync()).SessionId);

        await using var other = database.CreateContext(new TestTenantContext(OfficeId.New()));
        Assert.Empty(await other.Set<Session>().ToListAsync());
        Assert.Empty(await other.Set<RefreshToken>().ToListAsync());
        Assert.Empty(await other.Set<AccessEvent>().ToListAsync());
    }

    [Fact]
    public async Task AnotherOfficeCannotWriteTheseRows()
    {
        var officeId = OfficeId.New();
        var userId = UserId.New();
        var session = NewSession(officeId, userId);

        foreach (object row in new object[]
        {
            session,
            RefreshToken.Issue(officeId, session.Id, "hash", Now),
            AccessEvent.Record(officeId, Now, AccessEventType.LoginFailed, Guid.NewGuid()),
        })
        {
            await using var context = database.CreateContext(new TestTenantContext(OfficeId.New()));
            context.Add(row);
            await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        }
    }

    [Theory]
    [InlineData(EntityState.Modified)]
    [InlineData(EntityState.Deleted)]
    public async Task AccessEventsCanOnlyBeInserted(EntityState state)
    {
        var (officeId, _) = await SeedAsync();
        await using var context = database.CreateContext(new TestTenantContext(officeId));
        var stored = await context.Set<AccessEvent>().SingleAsync();

        context.Entry(stored).State = state;

        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task DatabaseRejectsASessionForAUserOfAnotherOffice()
    {
        var (_, session) = await SeedAsync();
        var otherOffice = OfficeId.New();
        await using var context = database.CreateContext(new TestTenantContext(otherOffice));
        context.Add(NewSession(otherOffice, session.UserId));

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        Assert.Equal(
            PostgresErrorCodes.ForeignKeyViolation,
            Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }

    private static Session NewSession(OfficeId officeId, UserId userId) =>
        Session.Open(officeId, userId, Now, TimeSpan.FromHours(8), TimeSpan.FromDays(30));

    private async Task<(OfficeId, Session)> SeedAsync()
    {
        var officeId = OfficeId.New();
        var user = User.Create(officeId, $"u{Guid.NewGuid():N}", "Session", await database.AddRoleAsync(officeId), CompanyScope.All()).Value;
        var session = NewSession(officeId, user.Id);
        await using var context = database.CreateContext(new TestTenantContext(officeId));
        context.Add(user);
        context.Add(session);
        context.Add(RefreshToken.Issue(officeId, session.Id, Guid.NewGuid().ToString("N"), Now));
        context.Add(AccessEvent.Record(
            officeId, Now, AccessEventType.LoginSucceeded, Guid.NewGuid(), user.Id, user.Id, session.Id));
        await context.SaveChangesAsync();
        return (officeId, session);
    }
}
