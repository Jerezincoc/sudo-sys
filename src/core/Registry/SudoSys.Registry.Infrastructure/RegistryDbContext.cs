using Microsoft.EntityFrameworkCore;
using SudoSys.Registry.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Registry.Infrastructure;

public sealed class RegistryDbContext(
    DbContextOptions<RegistryDbContext> options,
    ITenantContext tenantContext) : DbContext(options)
{
    public const string Schema = "registry";

    internal OfficeId RequiredOfficeId => tenantContext.OfficeId
        ?? throw new InvalidOperationException("A current office is required for Registry queries.");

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

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<OfficeId>().HaveConversion<OfficeIdConverter>();
        configurationBuilder.Properties<CompanyId>().HaveConversion<CompanyIdConverter>();
        configurationBuilder.Properties<PersonId>().HaveConversion<PersonIdConverter>();
        configurationBuilder.Properties<EmploymentId>().HaveConversion<EmploymentIdConverter>();
        configurationBuilder.Properties<Cnpj>().HaveConversion<CnpjConverter>();
        configurationBuilder.Properties<Cpf>().HaveConversion<CpfConverter>();
        configurationBuilder.Properties<Money>().HaveConversion<MoneyConverter>().HavePrecision(14, 2);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(RegistryDbContext).Assembly);

        modelBuilder.Entity<Company>().HasQueryFilter(company => company.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<Person>().HasQueryFilter(person => person.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<Employment>().HasQueryFilter(employment => employment.OfficeId == RequiredOfficeId);
    }

    private void GuardWrites()
    {
        foreach (var entry in ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            var officeId = entry.Entity switch
            {
                Company company => company.OfficeId,
                Person person => person.OfficeId,
                Employment employment => employment.OfficeId,
                // Entidade nova sem guarda não passa despercebida.
                _ => throw new InvalidOperationException("Unguarded Registry entity.")
            };
            if (officeId != RequiredOfficeId)
            {
                throw new InvalidOperationException("The aggregate does not belong to the current office.");
            }
        }
    }
}
