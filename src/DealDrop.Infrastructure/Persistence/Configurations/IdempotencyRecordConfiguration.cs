using DealDrop.Domain.Payments;
using DealDrop.Domain.Reservations;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.Infrastructure.Persistence.Configurations;

internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> builder)
    {
        builder.ToTable("idempotency_records", table => table.HasCheckConstraint(
            "ck_idempotency_records_payment_reservation", "payment_attempt_id IS NULL OR reservation_id IS NOT NULL"));
        builder.HasKey(record => record.Id).HasName("pk_idempotency_records");

        builder.Property(record => record.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(record => record.UserId).HasColumnName("user_id").HasColumnType("uuid");
        builder.Property(record => record.Operation).HasColumnName("operation").HasColumnType("varchar").IsRequired();
        builder.Property(record => record.IdempotencyKey).HasColumnName("idempotency_key").HasColumnType("varchar").IsRequired();
        builder.Property(record => record.RequestFingerprint).HasColumnName("request_fingerprint").IsRequired();
        builder.Property(record => record.ReservationId).HasColumnName("reservation_id").HasColumnType("uuid").IsRequired(false);
        builder.Property(record => record.PaymentAttemptId).HasColumnName("payment_attempt_id").HasColumnType("uuid").IsRequired(false);
        builder.Property(record => record.ResponseStatus).HasColumnName("response_status").IsRequired(false);
        builder.Property(record => record.ResponseBody).HasColumnName("response_body").HasColumnType("jsonb").IsRequired(false);
        builder.Property(record => record.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();

        builder.HasOne<DealDropUser>().WithMany().HasForeignKey(record => record.UserId)
            .HasConstraintName("fk_idempotency_records_users").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Reservation>().WithMany().HasForeignKey(record => record.ReservationId)
            .HasConstraintName("fk_idempotency_records_reservations").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PaymentAttempt>().WithMany()
            .HasForeignKey(record => new { record.ReservationId, record.PaymentAttemptId })
            .HasPrincipalKey(attempt => new { attempt.ReservationId, attempt.Id })
            .HasConstraintName("fk_idempotency_records_payment_and_reservation").OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(record => new { record.UserId, record.Operation, record.IdempotencyKey })
            .HasDatabaseName("ux_idempotency_records_user_operation_key").IsUnique();
        builder.HasIndex(record => new { record.ReservationId, record.PaymentAttemptId })
            .HasDatabaseName("ix_idempotency_records_reservation_payment");
    }
}
