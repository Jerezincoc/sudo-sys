using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SudoSys.Identity.Domain;

namespace SudoSys.Identity.Infrastructure;

internal sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    public void Configure(EntityTypeBuilder<Session> builder)
    {
        builder.ToTable("sessions");
        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(session => session.OfficeId).HasColumnName("office_id");
        builder.Property(session => session.UserId).HasColumnName("user_id");
        builder.Property(session => session.CreatedAt).HasColumnName("created_at");
        builder.Property(session => session.IdleExpiresAt).HasColumnName("idle_expires_at");
        builder.Property(session => session.AbsoluteExpiresAt).HasColumnName("absolute_expires_at");
        builder.Property(session => session.RevokedAt).HasColumnName("revoked_at");
        builder.Property(session => session.RevokeReason).HasColumnName("revoke_reason")
            .HasConversion<string>().HasMaxLength(40);
        builder.HasOne<User>().WithMany()
            .HasForeignKey(session => new { session.OfficeId, session.UserId })
            .HasPrincipalKey(user => new { user.OfficeId, user.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property<uint>("Version").IsRowVersion();
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");
        builder.HasKey(token => token.Id);
        builder.Property(token => token.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(token => token.OfficeId).HasColumnName("office_id");
        builder.Property(token => token.SessionId).HasColumnName("session_id");
        builder.Property(token => token.TokenHash).HasColumnName("token_hash").HasMaxLength(64).IsRequired();
        builder.Property(token => token.CreatedAt).HasColumnName("created_at");
        // Token de concorrência: duas rotações nunca consomem o mesmo token.
        builder.Property(token => token.ConsumedAt).HasColumnName("consumed_at").IsConcurrencyToken();
        builder.HasIndex(token => token.TokenHash).IsUnique();
        builder.HasOne<Session>().WithMany()
            .HasForeignKey(token => new { token.OfficeId, token.SessionId })
            .HasPrincipalKey(session => new { session.OfficeId, session.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AccessEventConfiguration : IEntityTypeConfiguration<AccessEvent>
{
    public void Configure(EntityTypeBuilder<AccessEvent> builder)
    {
        builder.ToTable("access_events");
        builder.HasKey(access => access.Id);
        builder.Property(access => access.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(access => access.OfficeId).HasColumnName("office_id");
        builder.Property(access => access.OccurredAt).HasColumnName("occurred_at");
        builder.Property(access => access.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(40);
        builder.Property(access => access.UserId).HasColumnName("user_id");
        builder.Property(access => access.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(access => access.SessionId).HasColumnName("session_id");
        builder.Property(access => access.CorrelationId).HasColumnName("correlation_id");
        builder.Property(access => access.RoleId).HasColumnName("role_id");
        builder.Property(access => access.Details).HasColumnName("details");
        builder.HasOne<User>().WithMany()
            .HasForeignKey(access => new { access.OfficeId, access.UserId })
            .HasPrincipalKey(user => new { user.OfficeId, user.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany()
            .HasForeignKey(access => new { access.OfficeId, access.ActorUserId })
            .HasPrincipalKey(user => new { user.OfficeId, user.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Session>().WithMany()
            .HasForeignKey(access => new { access.OfficeId, access.SessionId })
            .HasPrincipalKey(session => new { session.OfficeId, session.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(access => new { access.OfficeId, access.OccurredAt });
    }
}
