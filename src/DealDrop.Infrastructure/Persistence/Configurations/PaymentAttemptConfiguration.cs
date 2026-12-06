using DealDrop.Domain.Payments;
using DealDrop.Domain.Reservations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.Infrastructure.Persistence.Configurations;

internal sealed class PaymentAttemptConfiguration : IEntityTypeConfiguration<PaymentAttempt>
{
    public void Configure(EntityTypeBuilder<PaymentAttempt> builder)
    {
        builder.ToTable("payment_attempts", table =>
        {
            table.HasCheckConstraint("ck_payment_attempts_amount", "amount > 0 AND amount <> 'NaN'::numeric");
            table.HasCheckConstraint("ck_payment_attempts_currency", """currency COLLATE "C" ~ '^[A-Z]{3}$'""");
            table.HasCheckConstraint("ck_payment_attempts_status", "status IN ('Pending', 'Approved', 'Declined')");
            table.HasCheckConstraint("ck_payment_attempts_card_last_four",
                """card_last_four COLLATE "C" ~ '^[0-9]{4}$'""");
            table.HasCheckConstraint("ck_payment_attempts_reconciliation",
                "reconciliation_attempts >= 0 AND (status <> 'Pending' OR next_reconciliation_at IS NOT NULL)");
        });
        builder.HasKey(attempt => attempt.Id).HasName("pk_payment_attempts");
        builder.HasAlternateKey(attempt => new { attempt.ReservationId, attempt.Id })
            .HasName("ak_payment_attempts_reservation_id_id");

        builder.Property(attempt => attempt.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(attempt => attempt.ReservationId).HasColumnName("reservation_id").HasColumnType("uuid");
        builder.Property(attempt => attempt.ProviderKey).HasColumnName("provider_key").HasColumnType("varchar").IsRequired();
        builder.Property(attempt => attempt.ProviderChargeId).HasColumnName("provider_charge_id").HasColumnType("uuid").IsRequired(false);
        builder.Property(attempt => attempt.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(attempt => attempt.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
        builder.Property(attempt => attempt.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(attempt => attempt.CardLastFour).HasColumnName("card_last_four").HasMaxLength(4).IsRequired(false);
        builder.Property(attempt => attempt.MockScenario).HasColumnName("mock_scenario").HasColumnType("varchar").IsRequired();
        builder.Property(attempt => attempt.FailureReason).HasColumnName("failure_reason").IsRequired(false);
        builder.Property(attempt => attempt.ReconciliationAttempts).HasColumnName("reconciliation_attempts").IsRequired();
        builder.Property(attempt => attempt.NextReconciliationAt).HasColumnName("next_reconciliation_at")
            .HasColumnType("timestamptz").IsRequired(false);
        builder.Property(attempt => attempt.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(attempt => attempt.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(attempt => attempt.CompletedAt).HasColumnName("completed_at").HasColumnType("timestamptz").IsRequired(false);

        builder.HasOne<Reservation>().WithMany().HasForeignKey(attempt => attempt.ReservationId)
            .HasConstraintName("fk_payment_attempts_reservations").OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(attempt => attempt.ProviderKey).HasDatabaseName("ux_payment_attempts_provider_key").IsUnique();
        builder.HasIndex(attempt => attempt.ProviderChargeId).HasDatabaseName("ux_payment_attempts_provider_charge_id").IsUnique();
        builder.HasIndex(attempt => attempt.NextReconciliationAt).HasDatabaseName("ix_payment_attempts_pending_due")
            .HasFilter("status = 'Pending'");
        builder.HasIndex(attempt => attempt.ReservationId, "ux_payment_attempts_pending_reservation")
            .IsUnique().HasFilter("status = 'Pending'");
        builder.HasIndex(attempt => attempt.ReservationId, "ux_payment_attempts_approved_reservation")
            .IsUnique().HasFilter("status = 'Approved'");
    }
}
