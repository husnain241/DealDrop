using DealDrop.Domain.Reservations;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.Infrastructure.Persistence.Configurations;

internal sealed class ReservationStatusHistoryConfiguration : IEntityTypeConfiguration<ReservationStatusHistory>
{
    private const string AllowedStatuses = "('Held', 'PaymentPending', 'Confirmed', 'Cancelled', 'Expired')";

    public void Configure(EntityTypeBuilder<ReservationStatusHistory> builder)
    {
        builder.ToTable("reservation_status_history", table =>
        {
            table.HasCheckConstraint("ck_reservation_status_history_previous_status", $"previous_status IN {AllowedStatuses}");
            table.HasCheckConstraint("ck_reservation_status_history_new_status", $"new_status IN {AllowedStatuses}");
            table.HasCheckConstraint("ck_reservation_status_history_actor",
                "(actor_type = 'User' AND actor_user_id IS NOT NULL) OR (actor_type = 'System' AND actor_user_id IS NULL)");
        });
        builder.HasKey(history => history.Id).HasName("pk_reservation_status_history");

        builder.Property(history => history.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(history => history.ReservationId).HasColumnName("reservation_id").HasColumnType("uuid");
        builder.Property(history => history.PreviousStatus).HasColumnName("previous_status")
            .HasConversion<string>().HasMaxLength(16).IsRequired(false);
        builder.Property(history => history.NewStatus).HasColumnName("new_status")
            .HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(history => history.ActorUserId).HasColumnName("actor_user_id").HasColumnType("uuid").IsRequired(false);
        builder.Property(history => history.ActorType).HasColumnName("actor_type")
            .HasConversion<string>().HasMaxLength(6).IsRequired();
        builder.Property(history => history.Reason).HasColumnName("reason").IsRequired();
        builder.Property(history => history.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();

        builder.HasOne<Reservation>().WithMany().HasForeignKey(history => history.ReservationId)
            .HasConstraintName("fk_reservation_status_history_reservations").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DealDropUser>().WithMany().HasForeignKey(history => history.ActorUserId)
            .HasConstraintName("fk_reservation_status_history_actor").OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(history => new { history.ReservationId, history.CreatedAt })
            .HasDatabaseName("ix_reservation_status_history_reservation_created_at");
        builder.HasIndex(history => history.ActorUserId).HasDatabaseName("ix_reservation_status_history_actor");
    }
}
