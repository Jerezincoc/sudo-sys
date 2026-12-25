using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SudoSys.Payroll.Domain.Rubrics;
using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Infrastructure;

/// <summary>
/// Folha do módulo. As tabelas legais são nacionais, então não têm <c>office_id</c>: todo Escritório lê as
/// mesmas. Folha e movimento são do Escritório, filtrados e protegidos na escrita (OD-012).
/// </summary>
public sealed class PayrollDbContext(
    DbContextOptions<PayrollDbContext> options,
    ITenantContext tenantContext) : DbContext(options)
{
    public const string Schema = "payroll";

    internal OfficeId RequiredOfficeId => tenantContext.OfficeId
        ?? throw new InvalidOperationException("A current office is required for payroll runs.");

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
        configurationBuilder.Properties<Competencia>().HaveConversion<CompetenciaConverter>();
        configurationBuilder.Properties<Money>().HaveConversion<MoneyConverter>().HavePrecision(14, 2);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<InssTableRow>(table =>
        {
            Table(table, "inss_tables");
            table.HasMany(row => row.Bands).WithOne().HasForeignKey(band => band.EffectiveFrom);
        });
        modelBuilder.Entity<InssBandRow>(band =>
        {
            band.ToTable("inss_bands");
            band.HasKey(row => new { row.EffectiveFrom, row.UpTo });
            band.Property(row => row.EffectiveFrom).HasColumnName("effective_from");
            Money(band.Property(row => row.UpTo), "up_to");
            Rate(band.Property(row => row.Rate), "rate");
        });
        modelBuilder.Entity<IrrfTableRow>(table =>
        {
            Table(table, "irrf_tables");
            table.ToTable(builder => builder.HasCheckConstraint(
                "ck_irrf_tables_reduction",
                "num_nulls(reduction_full_up_to, reduction_max, reduction_phase_out_up_to, reduction_intercept, "
                + "reduction_slope) IN (0, 5)"));
            Money(table.Property(row => row.DependentDeduction), "dependent_deduction");
            Money(table.Property(row => row.SimplifiedDiscount), "simplified_discount");
            Money(table.Property(row => row.WithholdingWaiverLimit), "withholding_waiver_limit");
            table.Property(row => row.ReductionFullUpTo).HasColumnName("reduction_full_up_to").HasPrecision(14, 2);
            table.Property(row => row.ReductionMax).HasColumnName("reduction_max").HasPrecision(14, 2);
            table.Property(row => row.ReductionPhaseOutUpTo).HasColumnName("reduction_phase_out_up_to").HasPrecision(14, 2);
            table.Property(row => row.ReductionIntercept).HasColumnName("reduction_intercept").HasPrecision(14, 2);
            table.Property(row => row.ReductionSlope).HasColumnName("reduction_slope").HasPrecision(10, 8);
            table.HasMany(row => row.Bands).WithOne().HasForeignKey(band => band.EffectiveFrom);
        });
        modelBuilder.Entity<IrrfBandRow>(band =>
        {
            band.ToTable("irrf_bands");
            band.HasKey(row => new { row.EffectiveFrom, row.Position });
            band.Property(row => row.EffectiveFrom).HasColumnName("effective_from");
            band.Property(row => row.Position).HasColumnName("position").ValueGeneratedNever();
            band.Property(row => row.UpTo).HasColumnName("up_to").HasPrecision(14, 2);
            Rate(band.Property(row => row.Rate), "rate");
            Money(band.Property(row => row.Deduction), "deduction");
        });
        modelBuilder.Entity<FgtsTableRow>(table =>
        {
            Table(table, "fgts_tables");
            Rate(table.Property(row => row.Rate), "rate");
        });

        RunMapping.Map(modelBuilder);
        CalculationMapping.Map(modelBuilder);
        RubricMapping.Map(modelBuilder);
        modelBuilder.Entity<Rubric>().HasQueryFilter(row => row.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<RubricVersion>().HasQueryFilter(row => row.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<PayrollRun>().HasQueryFilter(run => run.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<Movement>().HasQueryFilter(movement => movement.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<MovementEntry>().HasQueryFilter(entry => entry.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<MovementChangeRow>().HasQueryFilter(change => change.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<MovementChangeEntryRow>().HasQueryFilter(entry => entry.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<CalculationJobRow>().HasQueryFilter(job => job.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<CalculationRow>().HasQueryFilter(row => row.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<CalculationLineRow>().HasQueryFilter(row => row.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<CalculationStepRow>().HasQueryFilter(row => row.OfficeId == RequiredOfficeId);
        modelBuilder.Entity<CalculationCheckRow>().HasQueryFilter(row => row.OfficeId == RequiredOfficeId);
    }

    private void GuardWrites()
    {
        foreach (var entry in ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if (entry.Entity is TableRow or InssBandRow or IrrfBandRow)
            {
                continue;
            }

            // A trilha só recebe linhas novas (o banco também recusa).
            if (entry.Entity is MovementChangeRow or MovementChangeEntryRow && entry.State != EntityState.Added)
            {
                throw new InvalidOperationException("The movement history is append-only.");
            }

            if (entry.Entity is CalculationCheckRow or CalculationLineRow or CalculationStepRow or CalculationRow
                && entry.State != EntityState.Added)
            {
                throw new InvalidOperationException("Calculation results and checks are append-only.");
            }

            if (entry.Entity is Rubric or RubricVersion && entry.State != EntityState.Added)
            {
                throw new InvalidOperationException("Rubric definitions are append-only.");
            }

            var officeId = entry.Entity switch
            {
                PayrollRun run => run.OfficeId,
                Movement movement => movement.OfficeId,
                MovementEntry line => line.OfficeId,
                MovementChangeRow change => change.OfficeId,
                MovementChangeEntryRow line => line.OfficeId,
                CalculationJobRow job => job.OfficeId,
                CalculationRow row => row.OfficeId,
                CalculationLineRow row => row.OfficeId,
                CalculationStepRow row => row.OfficeId,
                CalculationCheckRow row => row.OfficeId,
                Rubric row => row.OfficeId,
                RubricVersion row => row.OfficeId,
                // Entidade nova sem guarda não passa despercebida.
                _ => throw new InvalidOperationException("Unguarded Payroll entity.")
            };
            if (officeId != RequiredOfficeId)
            {
                throw new InvalidOperationException("The aggregate does not belong to the current office.");
            }
        }
    }

    // A vigência é a chave: duas versões no mesmo início deixariam o cálculo ambíguo.
    private static void Table<T>(EntityTypeBuilder<T> table, string name)
        where T : TableRow
    {
        table.ToTable(name, builder => builder.HasCheckConstraint(
            $"ck_{name}_first_day", "EXTRACT(DAY FROM effective_from) = 1"));
        table.HasKey(row => row.EffectiveFrom);
        table.Property(row => row.EffectiveFrom).HasColumnName("effective_from").ValueGeneratedNever();
        table.Property(row => row.Source).HasColumnName("source").HasMaxLength(300);
        table.Property(row => row.OfficiallyVerified).HasColumnName("officially_verified");
    }

    private static void Money(PropertyBuilder<decimal> property, string column) =>
        property.HasColumnName(column).HasPrecision(14, 2);

    private static void Rate(PropertyBuilder<decimal> property, string column) =>
        property.HasColumnName(column).HasPrecision(7, 6);
}
