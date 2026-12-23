using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SudoSys.Identity.Application;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Infrastructure;

public sealed class IdentityDbContext(
    DbContextOptions<IdentityDbContext> options,
    ITenantContext tenantContext) : DbContext(options)
{
    internal DbSet<User> Users => Set<User>();

    internal DbSet<Role> Roles => Set<Role>();

    internal DbSet<Office> Offices => Set<Office>();

    internal OfficeId RequiredOfficeId => tenantContext.OfficeId
        ?? throw new InvalidOperationException("A current office is required for Identity queries.");

    internal void EnsureCurrentOffice(OfficeId officeId)
    {
        if (officeId != RequiredOfficeId)
        {
            throw new InvalidOperationException("The aggregate does not belong to the current office.");
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        GuardWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // Vale para toda propriedade do tipo, inclusive as anuláveis e as chaves.
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<UserId>().HaveConversion<UserIdConverter>();
        configurationBuilder.Properties<RoleId>().HaveConversion<RoleIdConverter>();
        configurationBuilder.Properties<OfficeId>().HaveConversion<OfficeIdConverter>();
        configurationBuilder.Properties<SessionId>().HaveConversion<SessionIdConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("identity");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly);

        modelBuilder.Entity<User>().HasQueryFilter(user => user.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<Role>().HasQueryFilter(role => role.OfficeId == null || role.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<Session>().HasQueryFilter(session => session.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<RefreshToken>().HasQueryFilter(token => token.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<AccessEvent>().HasQueryFilter(access => access.OfficeId == RequiredOfficeId);
    }

    private void GuardWrites()
    {
        foreach (var entry in ChangeTracker.Entries<Office>().Where(IsPendingWrite))
        {
            EnsureCurrentOffice(entry.Entity.Id);
        }

        foreach (var entry in ChangeTracker.Entries<User>().Where(IsPendingWrite))
        {
            EnsureCurrentOffice(entry.Entity.OfficeId);
        }

        foreach (var entry in ChangeTracker.Entries<Role>().Where(IsPendingWrite))
        {
            if (entry.Entity.IsSystem)
            {
                throw new InvalidOperationException("System roles cannot be written by an office.");
            }

            EnsureCurrentOffice(entry.Entity.OfficeId!.Value);
        }

        foreach (var entry in ChangeTracker.Entries<Session>().Where(IsPendingWrite))
        {
            EnsureCurrentOffice(entry.Entity.OfficeId);
        }

        foreach (var entry in ChangeTracker.Entries<RefreshToken>().Where(IsPendingWrite))
        {
            EnsureCurrentOffice(entry.Entity.OfficeId);
        }

        foreach (var entry in ChangeTracker.Entries<AccessEvent>().Where(IsPendingWrite))
        {
            if (entry.State != EntityState.Added)
            {
                throw new InvalidOperationException("Access events can only be inserted.");
            }

            EnsureCurrentOffice(entry.Entity.OfficeId);
        }
    }

    private static bool IsPendingWrite(EntityEntry entry) =>
        entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted;
}
