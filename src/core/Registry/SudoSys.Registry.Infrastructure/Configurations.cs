using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SudoSys.Registry.Domain;

namespace SudoSys.Registry.Infrastructure;

internal static class Indexes
{
    public const string Cnpj = "ux_companies_office_cnpj";
    public const string Cpf = "ux_people_office_cpf";
    public const string Employment = "ux_employments_office_company_person_admission";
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
        builder.ToTable("employments", table => table.HasCheckConstraint(
            "ck_employments_base_salary", "base_salary > 0"));
        builder.HasKey(employment => employment.Id);
        builder.Property(employment => employment.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(employment => employment.OfficeId).HasColumnName("office_id");
        builder.Property(employment => employment.CompanyId).HasColumnName("company_id");
        builder.Property(employment => employment.PersonId).HasColumnName("person_id");
        builder.Property(employment => employment.AdmissionDate).HasColumnName("admission_date");
        builder.Property(employment => employment.BaseSalary).HasColumnName("base_salary");
        builder.Property(employment => employment.JobTitle).HasColumnName("job_title")
            .HasMaxLength(Employment.MaxJobTitleLength).IsRequired();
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
