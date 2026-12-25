using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SudoSys.Registry.Domain;

namespace SudoSys.Registry.Infrastructure;

internal static class Indexes
{
    public const string Cnpj = "ux_companies_office_cnpj";
    public const string Cpf = "ux_people_office_cpf";
    public const string Employment = "ux_employments_office_company_person_admission";
    public const string SalaryMonth = "ux_salary_records_office_employment_month";
}

internal sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(EntityTypeBuilder<Company> builder)
    {
        builder.ToTable("companies");
        builder.HasKey(company => company.Id);
        builder.Property(company => company.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(company => company.OfficeId).HasColumnName("office_id");
        builder.Property(company => company.LegalName).HasColumnName("legal_name")
            .HasMaxLength(Company.MaxLegalNameLength).IsRequired();
        builder.Property(company => company.Cnpj).HasColumnName("cnpj").HasMaxLength(14).IsRequired();
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasIndex(company => new { company.OfficeId, company.Cnpj }).IsUnique().HasDatabaseName(Indexes.Cnpj);
    }
}

internal sealed class PersonConfiguration : IEntityTypeConfiguration<Person>
{
    public void Configure(EntityTypeBuilder<Person> builder)
    {
        builder.ToTable("people");
        builder.HasKey(person => person.Id);
        builder.Property(person => person.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(person => person.OfficeId).HasColumnName("office_id");
        builder.Property(person => person.Name).HasColumnName("name").HasMaxLength(Person.MaxNameLength).IsRequired();
        builder.Property(person => person.Cpf).HasColumnName("cpf").HasMaxLength(11).IsRequired();
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasIndex(person => new { person.OfficeId, person.Cpf }).IsUnique().HasDatabaseName(Indexes.Cpf);
    }
}

internal sealed class EmploymentConfiguration : IEntityTypeConfiguration<Employment>
{
    public void Configure(EntityTypeBuilder<Employment> builder)
    {
        builder.ToTable("employments", table =>
        {
            table.HasCheckConstraint("ck_employments_termination",
                "(termination_date IS NULL) = (termination_reason IS NULL)");
            table.HasCheckConstraint("ck_employments_termination_date", "termination_date >= admission_date");
        });
        builder.HasKey(employment => employment.Id);
        builder.Property(employment => employment.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(employment => employment.OfficeId).HasColumnName("office_id");
        builder.Property(employment => employment.CompanyId).HasColumnName("company_id");
        builder.Property(employment => employment.PersonId).HasColumnName("person_id");
        builder.Property(employment => employment.AdmissionDate).HasColumnName("admission_date");
        builder.Property(employment => employment.SalaryRevision).HasColumnName("salary_revision");
        builder.Property(employment => employment.TerminationDate).HasColumnName("termination_date");
        builder.Property(employment => employment.TerminationReason).HasColumnName("termination_reason")
            .HasMaxLength(Employment.MaxTerminationReasonLength);
        builder.HasMany(employment => employment.TerminationChanges).WithOne()
            .HasForeignKey(change => new { change.OfficeId, change.EmploymentId })
            .HasPrincipalKey(employment => new { employment.OfficeId, employment.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(employment => employment.LeaveRevision).HasColumnName("leave_revision");
        builder.HasMany(employment => employment.Leaves).WithOne()
            .HasForeignKey(leave => new { leave.OfficeId, leave.EmploymentId })
            .HasPrincipalKey(employment => new { employment.OfficeId, employment.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Ignore(employment => employment.AdmissionCompetence);
        builder.HasMany(employment => employment.Salaries).WithOne()
            .HasForeignKey(record => new { record.OfficeId, record.EmploymentId })
            .HasPrincipalKey(employment => new { employment.OfficeId, employment.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasMany(employment => employment.Corrections).WithOne()
            .HasForeignKey(correction => new { correction.OfficeId, correction.EmploymentId })
            .HasPrincipalKey(employment => new { employment.OfficeId, employment.Id })
            .OnDelete(DeleteBehavior.Restrict);
        // FKs compostas: o banco recusa vínculo que cruze escritórios.
        builder.HasOne<Company>().WithMany()
            .HasForeignKey(employment => new { employment.OfficeId, employment.CompanyId })
            .HasPrincipalKey(company => new { company.OfficeId, company.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Person>().WithMany()
            .HasForeignKey(employment => new { employment.OfficeId, employment.PersonId })
            .HasPrincipalKey(person => new { person.OfficeId, person.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasIndex(employment => new
        {
            employment.OfficeId,
            employment.CompanyId,
            employment.PersonId,
            employment.AdmissionDate
        }).IsUnique().HasDatabaseName(Indexes.Employment);
    }
}

internal sealed class SalaryRecordConfiguration : IEntityTypeConfiguration<SalaryRecord>
{
    public void Configure(EntityTypeBuilder<SalaryRecord> builder)
    {
        builder.ToTable("salary_records", table =>
        {
            table.HasCheckConstraint("ck_salary_records_base_salary", "base_salary > 0");
            table.HasCheckConstraint("ck_salary_records_month", "EXTRACT(DAY FROM effective_from) = 1");
        });
        builder.HasKey(record => record.Id);
        builder.Property(record => record.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(record => record.OfficeId).HasColumnName("office_id");
        builder.Property(record => record.EmploymentId).HasColumnName("employment_id");
        builder.Property(record => record.EffectiveFrom).HasColumnName("effective_from").IsRequired();
        builder.Property(record => record.BaseSalary).HasColumnName("base_salary");
        builder.Property(record => record.JobTitle).HasColumnName("job_title")
            .HasMaxLength(Employment.MaxJobTitleLength).IsRequired();
        builder.Property(record => record.Reason).HasColumnName("reason").HasMaxLength(SalaryRecord.MaxReasonLength);
        builder.Property(record => record.CreatedBy).HasColumnName("created_by");
        builder.Property(record => record.CreatedAt).HasColumnName("created_at");
        builder.HasIndex(record => new { record.OfficeId, record.EmploymentId, record.EffectiveFrom })
            .IsUnique().HasDatabaseName(Indexes.SalaryMonth);
    }
}

internal sealed class SalaryCorrectionConfiguration : IEntityTypeConfiguration<SalaryCorrection>
{
    public void Configure(EntityTypeBuilder<SalaryCorrection> builder)
    {
        builder.ToTable("salary_corrections");
        builder.HasKey(correction => correction.Id);
        builder.Property(correction => correction.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(correction => correction.OfficeId).HasColumnName("office_id");
        builder.Property(correction => correction.EmploymentId).HasColumnName("employment_id");
        builder.Property(correction => correction.SalaryRecordId).HasColumnName("salary_record_id");
        builder.Property(correction => correction.EffectiveFromBefore).HasColumnName("effective_from_before").IsRequired();
        builder.Property(correction => correction.EffectiveFromAfter).HasColumnName("effective_from_after").IsRequired();
        builder.Property(correction => correction.SalaryBefore).HasColumnName("base_salary_before");
        builder.Property(correction => correction.SalaryAfter).HasColumnName("base_salary_after");
        builder.Property(correction => correction.JobTitleBefore).HasColumnName("job_title_before")
            .HasMaxLength(Employment.MaxJobTitleLength).IsRequired();
        builder.Property(correction => correction.JobTitleAfter).HasColumnName("job_title_after")
            .HasMaxLength(Employment.MaxJobTitleLength).IsRequired();
        builder.Property(correction => correction.ReasonBefore).HasColumnName("reason_before")
            .HasMaxLength(SalaryRecord.MaxReasonLength);
        builder.Property(correction => correction.ReasonAfter).HasColumnName("reason_after")
            .HasMaxLength(SalaryRecord.MaxReasonLength);
        builder.Property(correction => correction.ChangedBy).HasColumnName("changed_by");
        builder.Property(correction => correction.ChangedAt).HasColumnName("changed_at");
        builder.HasOne<SalaryRecord>().WithMany()
            .HasForeignKey(correction => new { correction.OfficeId, correction.SalaryRecordId })
            .HasPrincipalKey(record => new { record.OfficeId, record.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TerminationChangeConfiguration : IEntityTypeConfiguration<TerminationChange>
{
    public void Configure(EntityTypeBuilder<TerminationChange> builder)
    {
        builder.ToTable("termination_changes");
        builder.HasKey(change => change.Id);
        builder.Property(change => change.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(change => change.OfficeId).HasColumnName("office_id");
        builder.Property(change => change.EmploymentId).HasColumnName("employment_id");
        builder.Property(change => change.DateBefore).HasColumnName("date_before");
        builder.Property(change => change.DateAfter).HasColumnName("date_after");
        builder.Property(change => change.ReasonBefore).HasColumnName("reason_before")
            .HasMaxLength(Employment.MaxTerminationReasonLength);
        builder.Property(change => change.ReasonAfter).HasColumnName("reason_after")
            .HasMaxLength(Employment.MaxTerminationReasonLength);
        builder.Property(change => change.ChangedBy).HasColumnName("changed_by");
        builder.Property(change => change.ChangedAt).HasColumnName("changed_at");
    }
}

internal sealed class LeaveConfiguration : IEntityTypeConfiguration<Leave>
{
    public void Configure(EntityTypeBuilder<Leave> builder)
    {
        builder.ToTable("leaves", table =>
        {
            table.HasCheckConstraint("ck_leaves_period", "end_date >= start_date");
            table.HasCheckConstraint("ck_leaves_vacation",
                "(reason = '15') = (acquisition_start IS NOT NULL AND acquisition_end IS NOT NULL)");
            table.HasCheckConstraint("ck_leaves_sold_days", "sold_days BETWEEN 0 AND 10");
        });
        builder.HasKey(leave => leave.Id);
        builder.Property(leave => leave.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(leave => leave.OfficeId).HasColumnName("office_id");
        builder.Property(leave => leave.EmploymentId).HasColumnName("employment_id");
        builder.Property(leave => leave.Reason).HasColumnName("reason").HasMaxLength(2).IsRequired();
        builder.Property(leave => leave.StartDate).HasColumnName("start_date");
        builder.Property(leave => leave.EndDate).HasColumnName("end_date");
        builder.Property(leave => leave.AcquisitionStart).HasColumnName("acquisition_start");
        builder.Property(leave => leave.AcquisitionEnd).HasColumnName("acquisition_end");
        builder.Property(leave => leave.SoldDays).HasColumnName("sold_days");
        builder.Property(leave => leave.Note).HasColumnName("note").HasMaxLength(Leave.MaxNoteLength);
        builder.Property(leave => leave.CancellationReason).HasColumnName("cancellation_reason")
            .HasMaxLength(Leave.MaxNoteLength);
        builder.Property(leave => leave.CreatedBy).HasColumnName("created_by");
        builder.Property(leave => leave.CreatedAt).HasColumnName("created_at");
        builder.Ignore(leave => leave.IsCancelled);
        builder.Ignore(leave => leave.IsVacation);
        builder.Ignore(leave => leave.Days);
    }
}

internal sealed class FieldChangeConfiguration : IEntityTypeConfiguration<FieldChange>
{
    public void Configure(EntityTypeBuilder<FieldChange> builder)
    {
        // Sem FK: a linha aponta para empresa, pessoa ou vínculo.
        builder.ToTable("record_changes", table =>
        {
            table.HasCheckConstraint("ck_record_changes_record_type",
                "record_type IN ('company', 'person', 'employment', 'leave')");
            table.HasCheckConstraint("ck_record_changes_operation",
                "operation IN ('created', 'updated') AND (operation = 'created') = (value_before IS NULL)");
        });
        builder.HasKey(change => change.Id);
        builder.Property(change => change.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(change => change.OfficeId).HasColumnName("office_id");
        builder.Property(change => change.RecordType).HasColumnName("record_type").HasMaxLength(20)
            .HasConversion(type => Name(type), value => Enum.Parse<RecordType>(value, true));
        builder.Property(change => change.RecordId).HasColumnName("record_id");
        builder.Property(change => change.CompanyId).HasColumnName("company_id");
        builder.Property(change => change.Operation).HasColumnName("operation").HasMaxLength(20)
            .HasConversion(operation => Name(operation), value => Enum.Parse<ChangeOperation>(value, true));
        builder.Property(change => change.Field).HasColumnName("field").HasMaxLength(40).IsRequired();
        builder.Property(change => change.Before).HasColumnName("value_before").HasMaxLength(500);
        builder.Property(change => change.After).HasColumnName("value_after").HasMaxLength(500);
        builder.Property(change => change.ChangedBy).HasColumnName("changed_by");
        builder.Property(change => change.ChangedAt).HasColumnName("changed_at");
        builder.HasIndex(change => new { change.OfficeId, change.RecordType, change.RecordId });
        builder.HasIndex(change => new { change.OfficeId, change.CompanyId });
    }

    private static string Name<T>(T value)
        where T : struct, Enum => value.ToString().ToLowerInvariant();
}

internal sealed class HistoryRowConfiguration : IEntityTypeConfiguration<HistoryRow>
{
    public void Configure(EntityTypeBuilder<HistoryRow> builder)
    {
        builder.HasNoKey().ToView("history_entries");
        builder.Property(row => row.Id).HasColumnName("id");
        builder.Property(row => row.OfficeId).HasColumnName("office_id");
        builder.Property(row => row.Source).HasColumnName("source");
        builder.Property(row => row.RecordType).HasColumnName("record_type");
        builder.Property(row => row.RecordId).HasColumnName("record_id");
        builder.Property(row => row.CompanyId).HasColumnName("company_id");
        builder.Property(row => row.EmploymentId).HasColumnName("employment_id");
        builder.Property(row => row.Operation).HasColumnName("operation");
        builder.Property(row => row.Field).HasColumnName("field");
        builder.Property(row => row.ValueBefore).HasColumnName("value_before");
        builder.Property(row => row.ValueAfter).HasColumnName("value_after");
        builder.Property(row => row.ChangedBy).HasColumnName("changed_by");
        builder.Property(row => row.ChangedAt).HasColumnName("changed_at");
    }
}
