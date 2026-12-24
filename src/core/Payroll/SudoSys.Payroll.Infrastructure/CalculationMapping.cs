using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SudoSys.Payroll.Domain.Runs;

namespace SudoSys.Payroll.Infrastructure;

internal static class CalculationIndexes
{
    public const string JobKey = "ux_jobs_key";
}

/// <summary>Jobs, resultados e conferências. Como o movimento, sem FK para o Cadastro (OD-013).</summary>
internal static class CalculationMapping
{
    public static void Map(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CalculationJobRow>(job =>
        {
            job.ToTable("jobs");
            Key(job);
            job.Property(row => row.OfficeId).HasColumnName("office_id");
            job.Property(row => row.RunId).HasColumnName("run_id");
            job.Property(row => row.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(100);
            job.Property(row => row.SelectionHash).HasColumnName("selection_hash").HasMaxLength(64);
            job.Property(row => row.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
            job.Property(row => row.PreviousState).HasColumnName("previous_state").HasConversion<string>()
                .HasMaxLength(20);
            job.Property(row => row.RequestedBy).HasColumnName("requested_by");
            job.Property(row => row.StartedAtUtc).HasColumnName("started_at_utc");
            job.Property(row => row.FinishedAtUtc).HasColumnName("finished_at_utc");
            job.Property(row => row.Calculated).HasColumnName("calculated");
            job.Property(row => row.Unchanged).HasColumnName("unchanged");
            job.Property(row => row.Blocked).HasColumnName("blocked");
            job.Property(row => row.OffPayroll).HasColumnName("off_payroll");
            job.Property(row => row.ErrorCode).HasColumnName("error_code").HasMaxLength(100);
            job.HasAlternateKey(row => new { row.OfficeId, row.Id });
            job.HasOne<PayrollRun>().WithMany()
                .HasForeignKey(row => new { row.OfficeId, row.RunId })
                .HasPrincipalKey(run => new { run.OfficeId, run.Id })
                .OnDelete(DeleteBehavior.Restrict);
            job.HasIndex(row => new { row.OfficeId, row.IdempotencyKey })
                .IsUnique().HasDatabaseName(CalculationIndexes.JobKey);
            job.HasIndex(row => new { row.OfficeId, row.RunId })
                .IsUnique().HasFilter("status = 'Running'").HasDatabaseName("ux_jobs_running");
        });
        modelBuilder.Entity<CalculationRow>(calculation =>
        {
            calculation.ToTable("calculations");
            Key(calculation);
            calculation.Property(row => row.OfficeId).HasColumnName("office_id");
            calculation.Property(row => row.RunId).HasColumnName("run_id");
            calculation.Property(row => row.EmploymentId).HasColumnName("employment_id");
            calculation.Property(row => row.JobId).HasColumnName("job_id");
            calculation.Property(row => row.Fingerprint).HasColumnName("fingerprint").HasMaxLength(64);
            calculation.Property(row => row.Salary).HasColumnName("salary");
            calculation.Property(row => row.MonthSalaryInformed).HasColumnName("month_salary_informed");
            calculation.Property(row => row.Dependents).HasColumnName("dependents");
            calculation.Property(row => row.PaymentMonth).HasColumnName("payment_month");
            calculation.Property(row => row.AdmissionDate).HasColumnName("admission_date");
            calculation.Property(row => row.RoundingDecimals).HasColumnName("rounding_decimals");
            calculation.Property(row => row.RoundingMode).HasColumnName("rounding_mode").HasConversion<string>()
                .HasMaxLength(30);
            calculation.Property(row => row.EngineVersion).HasColumnName("engine_version").HasMaxLength(20);
            calculation.Property(row => row.UsedSimplifiedDiscount).HasColumnName("used_simplified_discount");
            calculation.Property(row => row.Earnings).HasColumnName("earnings");
            calculation.Property(row => row.Deductions).HasColumnName("deductions");
            calculation.Property(row => row.Inss).HasColumnName("inss");
            calculation.Property(row => row.Irrf).HasColumnName("irrf");
            calculation.Property(row => row.Net).HasColumnName("net");
            calculation.Property(row => row.Fgts).HasColumnName("fgts");
            calculation.Property(row => row.InssBase).HasColumnName("inss_base");
            calculation.Property(row => row.IrrfBase).HasColumnName("irrf_base");
            calculation.Property(row => row.FgtsBase).HasColumnName("fgts_base");
            calculation.Property(row => row.InssTableFrom).HasColumnName("inss_table_from");
            calculation.Property(row => row.InssTableSource).HasColumnName("inss_table_source").HasMaxLength(300);
            calculation.Property(row => row.IrrfTableFrom).HasColumnName("irrf_table_from");
            calculation.Property(row => row.IrrfTableSource).HasColumnName("irrf_table_source").HasMaxLength(300);
            calculation.Property(row => row.FgtsTableFrom).HasColumnName("fgts_table_from");
            calculation.Property(row => row.FgtsTableSource).HasColumnName("fgts_table_source").HasMaxLength(300);
            calculation.Property(row => row.CreatedBy).HasColumnName("created_by");
            calculation.Property(row => row.CreatedAtUtc).HasColumnName("created_at_utc");
            calculation.Property(row => row.ReplacedAtUtc).HasColumnName("replaced_at_utc");
            calculation.HasAlternateKey(row => new { row.OfficeId, row.Id });
            calculation.HasOne<CalculationJobRow>().WithMany()
                .HasForeignKey(row => new { row.OfficeId, row.JobId })
                .HasPrincipalKey(job => new { job.OfficeId, job.Id })
                .OnDelete(DeleteBehavior.Restrict);
            calculation.HasOne<PayrollRun>().WithMany()
                .HasForeignKey(row => new { row.OfficeId, row.RunId })
                .HasPrincipalKey(run => new { run.OfficeId, run.Id })
                .OnDelete(DeleteBehavior.Restrict);
            calculation.HasMany(row => row.Lines).WithOne().HasForeignKey(row => row.CalculationId)
                .OnDelete(DeleteBehavior.Restrict);
            calculation.HasMany(row => row.Steps).WithOne().HasForeignKey(row => row.CalculationId)
                .OnDelete(DeleteBehavior.Restrict);
            // Um só resultado vigente por vínculo na folha.
            calculation.HasIndex(row => new { row.OfficeId, row.RunId, row.EmploymentId })
                .IsUnique().HasFilter("replaced_at_utc IS NULL").HasDatabaseName("ux_calculations_current");
        });
        modelBuilder.Entity<CalculationLineRow>(line =>
        {
            line.ToTable("calculation_lines");
            Key(line);
            line.Property(row => row.OfficeId).HasColumnName("office_id");
            line.Property(row => row.CalculationId).HasColumnName("calculation_id");
            line.Property(row => row.Position).HasColumnName("position");
            line.Property(row => row.Kind).HasColumnName("kind").HasMaxLength(20);
            line.Property(row => row.Description).HasColumnName("description")
                .HasMaxLength(MovementContent.MaxDescriptionLength);
            line.Property(row => row.Amount).HasColumnName("amount");
            line.Property(row => row.Inss).HasColumnName("inss");
            line.Property(row => row.Irrf).HasColumnName("irrf");
            line.Property(row => row.Fgts).HasColumnName("fgts");
        });
        modelBuilder.Entity<CalculationStepRow>(step =>
        {
            step.ToTable("calculation_steps");
            Key(step);
            step.Property(row => row.OfficeId).HasColumnName("office_id");
            step.Property(row => row.CalculationId).HasColumnName("calculation_id");
            step.Property(row => row.Position).HasColumnName("position");
            step.Property(row => row.Tax).HasColumnName("tax").HasMaxLength(10);
            step.Property(row => row.Kind).HasColumnName("kind").HasMaxLength(40);
            step.Property(row => row.Base).HasColumnName("base");
            step.Property(row => row.Rate).HasColumnName("rate");
            step.Property(row => row.Value).HasColumnName("value");
            step.Property(row => row.Quantity).HasColumnName("quantity");
            // Sem precisão declarada, o EF limitaria as casas.
            step.Property(row => row.Base).HasColumnType("numeric");
            step.Property(row => row.Rate).HasColumnType("numeric");
            step.Property(row => row.Value).HasColumnType("numeric");
        });
        modelBuilder.Entity<CalculationCheckRow>(check =>
        {
            check.ToTable("checks");
            check.HasKey(row => row.Id);
            check.Property(row => row.Id).HasColumnName("id").UseIdentityAlwaysColumn();
            check.Property(row => row.OfficeId).HasColumnName("office_id");
            check.Property(row => row.CalculationId).HasColumnName("calculation_id");
            check.Property(row => row.Checked).HasColumnName("checked");
            check.Property(row => row.AuthorId).HasColumnName("author_id");
            check.Property(row => row.AtUtc).HasColumnName("at_utc");
            check.HasOne<CalculationRow>().WithMany()
                .HasForeignKey(row => new { row.OfficeId, row.CalculationId })
                .HasPrincipalKey(calculation => new { calculation.OfficeId, calculation.Id })
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void Key<T>(EntityTypeBuilder<T> entity)
        where T : class
    {
        entity.HasKey("Id");
        entity.Property<Guid>("Id").HasColumnName("id").ValueGeneratedNever();
    }
}
