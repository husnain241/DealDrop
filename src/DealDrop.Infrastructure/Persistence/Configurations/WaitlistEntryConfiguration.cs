using DealDrop.Domain.Deals;
using DealDrop.Domain.Reservations;
using DealDrop.Domain.Waitlist;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.Infrastructure.Persistence.Configurations;

internal sealed class WaitlistEntryConfiguration : IEntityTypeConfiguration<WaitlistEntry>
{
    public void Configure(EntityTypeBuilder<WaitlistEntry> builder)
    {
        builder.ToTable("waitlist_entries", table =>
        {
            table.HasCheckConstraint("ck_waitlist_entries_offer_time", """
                updated_at >= created_at AND
                ((offered_at IS NULL AND offer_expires_at IS NULL) OR
                 (offered_at IS NOT NULL AND offer_expires_at IS NOT NULL AND
                  offered_at >= created_at AND offered_at <= updated_at AND offer_expires_at > offered_at))
                """);
            table.HasCheckConstraint("ck_waitlist_entries_state", """
                (status = 'Waiting' AND offered_at IS NULL AND reason IS NULL) OR
                (status = 'Offered' AND offered_at IS NOT NULL AND reason IS NULL) OR
                (status = 'Claimed' AND offered_at IS NOT NULL AND reason IS NULL) OR
                (status = 'Expired' AND offered_at IS NOT NULL AND updated_at >= offer_expires_at AND
                 reason IS NOT NULL AND reason IN ('OfferExpired', 'DealEnded')) OR
                (status = 'Cancelled' AND reason IS NOT NULL AND
                 reason IN ('CustomerIneligible', 'CustomerLimitReached', 'DealEnded', 'LeftWaitlist', 'OfferDeclined'))
                """);
            table.HasCheckConstraint("ck_waitlist_entries_claim", """
                (status = 'Claimed' AND reservation_id IS NOT NULL AND claimed_at IS NOT NULL AND
                 claimed_at >= offered_at AND claimed_at < offer_expires_at AND claimed_at <= updated_at) OR
                (status <> 'Claimed' AND reservation_id IS NULL AND claimed_at IS NULL)
                """);
        });
        builder.HasKey(entry => entry.Id).HasName("pk_waitlist_entries");
        builder.HasAlternateKey(entry => new { entry.DealId, entry.Id }).HasName("ak_waitlist_entries_deal_id_id");
        builder.Property(entry => entry.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(entry => entry.DealId).HasColumnName("deal_id");
        builder.Property(entry => entry.CustomerId).HasColumnName("customer_id");
        builder.Property(entry => entry.QueueSequence).HasColumnName("queue_sequence").UseIdentityAlwaysColumn();
        builder.Property(entry => entry.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(9);
        builder.Property(entry => entry.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(entry => entry.OfferedAt).HasColumnName("offered_at").HasColumnType("timestamptz");
        builder.Property(entry => entry.OfferExpiresAt).HasColumnName("offer_expires_at").HasColumnType("timestamptz");
        builder.Property(entry => entry.ClaimedAt).HasColumnName("claimed_at").HasColumnType("timestamptz");
        builder.Property(entry => entry.ReservationId).HasColumnName("reservation_id");
        builder.Property(entry => entry.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        builder.Property(entry => entry.Reason).HasColumnName("reason").HasConversion<string>().HasMaxLength(24);

        builder.HasOne<Deal>().WithMany().HasForeignKey(entry => entry.DealId)
            .HasConstraintName("fk_waitlist_entries_deals").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DealDropUser>().WithMany().HasForeignKey(entry => entry.CustomerId)
            .HasConstraintName("fk_waitlist_entries_customer").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Reservation>().WithMany()
            .HasForeignKey(entry => new { entry.DealId, entry.CustomerId, entry.ReservationId })
            .HasPrincipalKey(reservation => new { reservation.DealId, reservation.CustomerId, reservation.Id })
            .HasConstraintName("fk_waitlist_entries_reservation_customer_deal").OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(entry => new { entry.DealId, entry.CustomerId }).IsUnique()
            .HasFilter("status IN ('Waiting', 'Offered')").HasDatabaseName("ux_waitlist_entries_active_customer_deal");
        builder.HasIndex(entry => entry.ReservationId).IsUnique().HasFilter("reservation_id IS NOT NULL")
            .HasDatabaseName("ux_waitlist_entries_reservation");
        builder.HasIndex(entry => new { entry.DealId, entry.CreatedAt, entry.QueueSequence })
            .HasDatabaseName("ix_waitlist_entries_deal_fifo");
        builder.HasIndex(entry => new { entry.CustomerId, entry.QueueSequence })
            .HasDatabaseName("ix_waitlist_entries_customer_sequence");
        builder.HasIndex(entry => new { entry.OfferExpiresAt, entry.DealId }).HasFilter("status = 'Offered'")
            .HasDatabaseName("ix_waitlist_entries_offers_expiry");
        builder.HasIndex(entry => new { entry.DealId, entry.OfferedAt }).HasFilter("offered_at IS NOT NULL")
            .HasDatabaseName("ix_waitlist_entries_deal_offered_at");
    }
}
