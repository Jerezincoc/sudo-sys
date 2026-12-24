using System.Collections.Immutable;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SudoSys.Identity.Domain;
using SudoSys.SharedKernel;

namespace SudoSys.Identity.Infrastructure;

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    /// <summary>Índice sobre <c>lower(name)</c>, criado por SQL na migration: o EF não o descreve.</summary>
    internal const string UniqueName = "ux_roles_office_name";

    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.ToTable("roles", table => table.HasCheckConstraint(
            "ck_roles_system_office", "is_system = (office_id IS NULL)"));
        builder.HasKey(role => role.Id);
        builder.Property(role => role.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(role => role.OfficeId).HasColumnName("office_id");
        builder.Property(role => role.Name).HasColumnName("name").HasMaxLength(80).IsRequired();
        builder.Property(role => role.IsSystem).HasColumnName("is_system").IsRequired();
        builder.Ignore(role => role.Permissions);
        builder.Property<ImmutableHashSet<Permission>>("_permissions")
            .HasColumnName("permissions")
            .HasConversion(CollectionConversions.Permissions, CollectionConversions.SetComparer<Permission>())
            .IsRequired();
        // xmin do PostgreSQL: gravação sobre leitura velha falha em vez de sobrescrever.
        builder.Property<uint>("Version").IsRowVersion();
        builder.HasIndex(role => role.OfficeId);
    }
}
