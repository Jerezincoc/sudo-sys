using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using SudoSys.Payroll.Domain.Runs;
using SudoSys.SharedKernel;

namespace SudoSys.Payroll.Infrastructure;

internal sealed class OfficeIdConverter() : ValueConverter<OfficeId, Guid>(id => id.Value, value => OfficeId.From(value).Value);

internal sealed class CompanyIdConverter() : ValueConverter<CompanyId, Guid>(id => id.Value, value => CompanyId.From(value).Value);

internal sealed class CompetenciaConverter() : ValueConverter<Competencia, DateOnly>(
    month => new DateOnly(month.Year, month.Month, 1), date => Competencia.Create(date.Year, date.Month).Value);

internal sealed class MoneyConverter() : ValueConverter<Money, decimal>(money => money.Amount, value => new Money(value));

internal static class RunIndexes
{
    public const string RunScope = "ux_runs_scope";
    public const string MovementEmployment = "ux_movements_run_employment";
}

/// <summary>Folha e movimento. Sem FK para o Cadastro: empresa e vínculo são só identificadores (OD-013).</summary>
internal static class RunMapping
{
    public static void Map(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PayrollRun>(run =>
        {
            run.ToTable("runs");
            Key(run, nameof(PayrollRun.Id));
            run.Property(row => row.OfficeId).HasColumnName("office_id");
            run.Property(row => row.CompanyId).HasColumnName("company_id");
            run.Property(row => row.Competence).HasColumnName("competence");
            run.Property(row => row.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(20);
            run.Property(row => row.PaymentMonth).HasColumnName("payment_month");
            run.Property(row => row.State).HasColumnName("state").HasConversion<string>().HasMaxLength(20);
            run.Property<uint>("Version").IsRowVersion();
            run.HasAlternateKey(row => new { row.OfficeId, row.Id });
            run.HasIndex(row => new { row.OfficeId, row.CompanyId, row.Competence, row.Kind })
                .IsUnique().HasDatabaseName(RunIndexes.RunScope);
        });
        modelBuilder.Entity<Movement>(movement =>
        {
            movement.ToTable("movements", table => table.HasCheckConstraint(
                "ck_movements_dependents", "dependents BETWEEN 0 AND 99"));
            Key(movement, nameof(Movement.Id));
            movement.Ignore(row => row.Content);
            movement.Property(row => row.OfficeId).HasColumnName("office_id");
            movement.Property(row => row.RunId).HasColumnName("run_id");
            movement.Property(row => row.EmploymentId).HasColumnName("employment_id");
            movement.Property(row => row.Dependents).HasColumnName("dependents");
            movement.Property(row => row.MonthSalary).HasColumnName("month_salary");
            movement.Property(row => row.MonthSalaryReason).HasColumnName("month_salary_reason")
                .HasMaxLength(MovementContent.MaxTextLength);
            movement.Property(row => row.OffPayroll).HasColumnName("off_payroll");
            movement.Property(row => row.OffPayrollReason).HasColumnName("off_payroll_reason")
                .HasMaxLength(MovementContent.MaxTextLength);
            movement.Property(row => row.UpdatedAtUtc).HasColumnName("updated_at_utc");
            movement.Property<uint>("Version").IsRowVersion();
            movement.HasAlternateKey(row => new { row.OfficeId, row.Id });
            movement.HasOne<PayrollRun>().WithMany()
                .HasForeignKey(row => new { row.OfficeId, row.RunId })
                .HasPrincipalKey(run => new { run.OfficeId, run.Id })
                .OnDelete(DeleteBehavior.Restrict);
            movement.HasMany(row => row.Entries).WithOne().HasForeignKey("MovementId").IsRequired()
                .OnDelete(DeleteBehavior.Cascade);
            movement.HasIndex(row => new { row.OfficeId, row.RunId, row.EmploymentId })
                .IsUnique().HasDatabaseName(RunIndexes.MovementEmployment);
        });
        modelBuilder.Entity<MovementEntry>(entry =>
        {
            entry.ToTable("movement_entries", table => table.HasCheckConstraint(
                "ck_movement_entries_amount", "amount > 0"));
            Key(entry, nameof(MovementEntry.Id));
            entry.Ignore(row => row.Content);
            entry.Property(row => row.OfficeId).HasColumnName("office_id");
            entry.Property<Guid>("MovementId").HasColumnName("movement_id");
            entry.Property(row => row.Position).HasColumnName("position");
            entry.Property(row => row.Description).HasColumnName("description")
                .HasMaxLength(MovementContent.MaxDescriptionLength);
            entry.Property(row => row.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(20);
            entry.Property(row => row.Amount).HasColumnName("amount");
            entry.Property(row => row.Inss).HasColumnName("inss");
            entry.Property(row => row.Irrf).HasColumnName("irrf");
            entry.Property(row => row.Fgts).HasColumnName("fgts");
        });
        modelBuilder.Entity<MovementChangeRow>(change =>
        {
            change.ToTable("movement_changes");
            Key(change, nameof(MovementChangeRow.Id));
            change.Property(row => row.OfficeId).HasColumnName("office_id");
            change.Property(row => row.MovementId).HasColumnName("movement_id");
            change.Property(row => row.RunId).HasColumnName("run_id");
            change.Property(row => row.EmploymentId).HasColumnName("employment_id");
            change.Property(row => row.AuthorId).HasColumnName("author_id");
            change.Property(row => row.ChangedAtUtc).HasColumnName("changed_at_utc");
            change.Property(row => row.BeforeDependents).HasColumnName("before_dependents");
            change.Property(row => row.BeforeMonthSalary).HasColumnName("before_month_salary");
            change.Property(row => row.BeforeMonthSalaryReason).HasColumnName("before_month_salary_reason")
                .HasMaxLength(MovementContent.MaxTextLength);
            change.Property(row => row.BeforeOffPayroll).HasColumnName("before_off_payroll");
            change.Property(row => row.BeforeOffPayrollReason).HasColumnName("before_off_payroll_reason")
                .HasMaxLength(MovementContent.MaxTextLength);
            change.Property(row => row.AfterDependents).HasColumnName("after_dependents");
            change.Property(row => row.AfterMonthSalary).HasColumnName("after_month_salary");
            change.Property(row => row.AfterMonthSalaryReason).HasColumnName("after_month_salary_reason")
                .HasMaxLength(MovementContent.MaxTextLength);
            change.Property(row => row.AfterOffPayroll).HasColumnName("after_off_payroll");
            change.Property(row => row.AfterOffPayrollReason).HasColumnName("after_off_payroll_reason")
                .HasMaxLength(MovementContent.MaxTextLength);
            change.HasOne<Movement>().WithMany()
                .HasForeignKey(row => new { row.OfficeId, row.MovementId })
                .HasPrincipalKey(movement => new { movement.OfficeId, movement.Id })
                .OnDelete(DeleteBehavior.Restrict);
            change.HasMany(row => row.Entries).WithOne().HasForeignKey(row => row.ChangeId)
                .OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<MovementChangeEntryRow>(entry =>
        {
            entry.ToTable("movement_change_entries");
            Key(entry, nameof(MovementChangeEntryRow.Id));
            entry.Property(row => row.OfficeId).HasColumnName("office_id");
            entry.Property(row => row.ChangeId).HasColumnName("change_id");
            entry.Property(row => row.BeforeChange).HasColumnName("before_change");
            entry.Property(row => row.Position).HasColumnName("position");
            entry.Property(row => row.Description).HasColumnName("description")
                .HasMaxLength(MovementContent.MaxDescriptionLength);
            entry.Property(row => row.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(20);
            entry.Property(row => row.Amount).HasColumnName("amount");
            entry.Property(row => row.Inss).HasColumnName("inss");
            entry.Property(row => row.Irrf).HasColumnName("irrf");
            entry.Property(row => row.Fgts).HasColumnName("fgts");
        });
    }

    // Os identificadores vêm da aplicação: com geração no banco, o EF trataria linha nova como alteração.
    private static void Key<T>(EntityTypeBuilder<T> entity, string property)
        where T : class
    {
        entity.HasKey(property);
        entity.Property<Guid>(property).HasColumnName("id").ValueGeneratedNever();
    }
}
