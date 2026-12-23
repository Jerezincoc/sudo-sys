using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SudoSys.Identity.Domain;

namespace SudoSys.Identity.Infrastructure;

internal sealed class OfficeConfiguration : IEntityTypeConfiguration<Office>
{
    /// <summary>Índice único sobre uma constante, criado na migration: no máximo uma linha.</summary>
    public const string SingleRowIndex = "ux_offices_single_row";

    public void Configure(EntityTypeBuilder<Office> builder)
    {
        builder.ToTable("offices");
        builder.HasKey(office => office.Id);
        builder.Property(office => office.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(office => office.CreatedAt).HasColumnName("created_at");
        builder.Property(office => office.MasterUserId).HasColumnName("master_user_id");
        builder.Property(office => office.MasterRoleId).HasColumnName("master_role_id");
        builder.Property(office => office.RecoveryCodeHash).HasColumnName("recovery_code_hash")
            .HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany()
            .HasForeignKey(office => new { office.Id, office.MasterUserId })
            .HasPrincipalKey(user => new { user.OfficeId, user.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Role>().WithMany()
            .HasForeignKey(office => office.MasterRoleId)
            .OnDelete(DeleteBehavior.Restrict);
        // O código de recuperação vale um uso só, mesmo com dois ao mesmo tempo.
        builder.Property<uint>("Version").IsRowVersion();
    }
}
