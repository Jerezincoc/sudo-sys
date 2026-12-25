using Microsoft.EntityFrameworkCore;
using SudoSys.Payroll.Domain.Rubrics;

namespace SudoSys.Payroll.Infrastructure;

internal static class RubricMapping
{
    public static void Map(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Rubric>(rubric =>
        {
            rubric.ToTable("rubrics", table => table.HasCheckConstraint(
                "ck_rubrics_code", $"code BETWEEN 1 AND {Rubric.MaxCode}"));
            rubric.HasKey(row => row.Id);
            rubric.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            rubric.Property(row => row.OfficeId).HasColumnName("office_id");
            rubric.Property(row => row.Code).HasColumnName("code");
            rubric.HasAlternateKey(row => new { row.OfficeId, row.Id });
            rubric.HasIndex(row => new { row.OfficeId, row.Code }).IsUnique();
        });
        modelBuilder.Entity<RubricVersion>(version =>
        {
            version.ToTable("rubric_versions");
            version.HasKey(row => row.Id);
            version.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
            version.Property(row => row.OfficeId).HasColumnName("office_id");
            version.Property(row => row.RubricId).HasColumnName("rubric_id");
            version.Property(row => row.Revision).HasColumnName("revision");
            version.Property(row => row.EffectiveFrom).HasColumnName("effective_from");
            version.Property(row => row.Name).HasColumnName("name").HasMaxLength(Rubric.MaxNameLength);
            version.Property(row => row.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(30);
            version.Property(row => row.Input).HasColumnName("input").HasConversion<string>().HasMaxLength(20);
            version.Property(row => row.Class).HasColumnName("class").HasConversion<string>().HasMaxLength(30);
            version.Property(row => row.Nature).HasColumnName("nature").HasMaxLength(4);
            version.Property(row => row.Factor).HasColumnName("factor").HasPrecision(12, 6);
            version.Property(row => row.FormulaText).HasColumnName("formula")
                .HasMaxLength(Formula.MaxLength);
            version.Property(row => row.GrammarVersion).HasColumnName("grammar_version");
            version.Property(row => row.Inss).HasColumnName("inss");
            version.Property(row => row.Irrf).HasColumnName("irrf");
            version.Property(row => row.Fgts).HasColumnName("fgts");
            version.Property(row => row.VacationAverage).HasColumnName("vacation_average")
                .HasConversion<string>().HasMaxLength(20);
            version.Property(row => row.AuthorId).HasColumnName("author_id");
            version.Property(row => row.CreatedAtUtc).HasColumnName("created_at_utc");
            version.HasOne<Rubric>().WithMany()
                .HasForeignKey(row => new { row.OfficeId, row.RubricId })
                .HasPrincipalKey(rubric => new { rubric.OfficeId, rubric.Id })
                .OnDelete(DeleteBehavior.Restrict);
            version.HasIndex(row => new { row.OfficeId, row.RubricId, row.Revision }).IsUnique();
        });
    }
}
