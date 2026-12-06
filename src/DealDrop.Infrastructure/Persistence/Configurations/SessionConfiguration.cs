using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.Infrastructure.Persistence.Configurations;

internal sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    public void Configure(EntityTypeBuilder<Session> builder)
    {
        builder.ToTable("sessions", table => table.HasCheckConstraint("ck_sessions_expiry", "expires_at > created_at"));
        builder.HasKey(session => session.Id).HasName("pk_sessions");

        builder.Property(session => session.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(session => session.UserId).HasColumnName("user_id").HasColumnType("uuid");
        builder.Property(session => session.SessionTokenHash).HasColumnName("session_token_hash").IsRequired();
        builder.Property(session => session.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(session => session.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(session => session.RevokedAt).HasColumnName("revoked_at").HasColumnType("timestamptz").IsRequired(false);

        builder.HasOne<DealDropUser>().WithMany().HasForeignKey(session => session.UserId)
            .HasConstraintName("fk_sessions_users").OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(session => session.SessionTokenHash).HasDatabaseName("ux_sessions_token_hash").IsUnique();
        builder.HasIndex(session => session.UserId).HasDatabaseName("ix_sessions_user_id");
        builder.HasIndex(session => session.ExpiresAt).HasDatabaseName("ix_sessions_expires_at");
    }
}
