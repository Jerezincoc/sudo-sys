using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace SudoSys.Payroll.Infrastructure;

/// <summary>
/// Tabelas legais. São nacionais, então não têm <c>office_id</c>: todo Escritório lê as mesmas.
/// </summary>
public sealed class PayrollDbContext(DbContextOptions<PayrollDbContext> options) : DbContext(options)
{
    public const string Schema = "payroll";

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
