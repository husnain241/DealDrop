using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.PaymentMock.Persistence;

internal sealed class ChargeConfiguration : IEntityTypeConfiguration<Charge>
{
    public void Configure(EntityTypeBuilder<Charge> builder)
    {
        builder.ToTable("charges", table =>
        {
            table.HasCheckConstraint("ck_charges_amount_positive", "amount > 0 AND amount <> 'NaN'::numeric");
            table.HasCheckConstraint("ck_charges_currency", "currency ~ '^[A-Z]{3}$'");
            table.HasCheckConstraint("ck_charges_status", "status IN ('Pending', 'Approved', 'Declined')");
            table.HasCheckConstraint("ck_charges_resolved_outcome", "resolved_outcome IN ('Approved', 'Declined')");
            table.HasCheckConstraint("ck_charges_card_last_four", "card_last_four ~ '^[0-9]{4}$'");
        });

        builder.HasKey(charge => charge.Id).HasName("pk_charges");
        builder.Property(charge => charge.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(charge => charge.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(200).IsRequired();
        builder.Property(charge => charge.ReservationReference).HasColumnName("reservation_reference").IsRequired();
        builder.Property(charge => charge.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(charge => charge.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
        builder.Property(charge => charge.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(charge => charge.CardLastFour).HasColumnName("card_last_four").HasMaxLength(4).IsRequired(false);
        builder.Property(charge => charge.Scenario).HasColumnName("scenario").HasMaxLength(100).IsRequired();
        builder.Property(charge => charge.ResolvedOutcome).HasColumnName("resolved_outcome").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(charge => charge.RequestFingerprint).HasColumnName("request_fingerprint").IsRequired();
        builder.Property(charge => charge.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(charge => charge.ResolveAt).HasColumnName("resolve_at").IsRequired(false);
        builder.Property(charge => charge.CompletedAt).HasColumnName("completed_at").IsRequired(false);

        builder.HasIndex(charge => charge.IdempotencyKey).HasDatabaseName("ux_charges_idempotency_key").IsUnique();
        builder.HasIndex(charge => charge.ResolveAt).HasDatabaseName("ix_charges_pending_resolve_at")
            .HasFilter("status = 'Pending'");
    }
}
