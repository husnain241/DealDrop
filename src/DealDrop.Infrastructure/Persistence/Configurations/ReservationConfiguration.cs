using DealDrop.Domain.Deals;
using DealDrop.Domain.Reservations;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.Infrastructure.Persistence.Configurations;

internal sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> builder)
    {
        builder.ToTable("reservations", table =>
        {
            table.HasCheckConstraint("ck_reservations_quantity", "quantity > 0");
            table.HasCheckConstraint("ck_reservations_unit_price",
                "unit_price > 0 AND unit_price <> 'NaN'::numeric");
            table.HasCheckConstraint("ck_reservations_total", "quantity * unit_price <= 9999999999999999.99");
            table.HasCheckConstraint("ck_reservations_currency", """currency COLLATE "C" ~ '^[A-Z]{3}$'""");
            table.HasCheckConstraint("ck_reservations_expiry", "expires_at > created_at");
            table.HasCheckConstraint("ck_reservations_status",
                "status IN ('Held', 'PaymentPending', 'Confirmed', 'Cancelled', 'Expired')");
        });
        builder.HasKey(reservation => reservation.Id).HasName("pk_reservations");
        builder.HasAlternateKey(reservation => new { reservation.DealId, reservation.Id })
            .HasName("ak_reservations_deal_id_id");

        builder.Property(reservation => reservation.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(reservation => reservation.DealId).HasColumnName("deal_id").HasColumnType("uuid");
        builder.Property(reservation => reservation.CustomerId).HasColumnName("customer_id").HasColumnType("uuid");
        builder.Property(reservation => reservation.Quantity).HasColumnName("quantity").IsRequired();
        builder.Property(reservation => reservation.UnitPrice).HasColumnName("unit_price").HasPrecision(18, 2).IsRequired();
        builder.Ignore(reservation => reservation.TotalAmount);
        builder.Property(reservation => reservation.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
        builder.Property(reservation => reservation.Status).HasColumnName("status")
            .HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(reservation => reservation.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(reservation => reservation.ExpiresAt).HasColumnName("expires_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(reservation => reservation.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(reservation => reservation.ConfirmedAt).HasColumnName("confirmed_at").HasColumnType("timestamptz").IsRequired(false);
        builder.Property(reservation => reservation.CancelledAt).HasColumnName("cancelled_at").HasColumnType("timestamptz").IsRequired(false);
        builder.Property(reservation => reservation.ExpiredAt).HasColumnName("expired_at").HasColumnType("timestamptz").IsRequired(false);

        builder.HasOne<Deal>().WithMany().HasForeignKey(reservation => reservation.DealId)
            .HasConstraintName("fk_reservations_deals").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DealDropUser>().WithMany().HasForeignKey(reservation => reservation.CustomerId)
            .HasConstraintName("fk_reservations_customer").OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(reservation => new { reservation.DealId, reservation.CustomerId, reservation.Status })
            .HasDatabaseName("ix_reservations_deal_customer_status");
        builder.HasIndex(reservation => new { reservation.CustomerId, reservation.CreatedAt })
            .HasDatabaseName("ix_reservations_customer_created_at");
        builder.HasIndex(reservation => new { reservation.DealId, reservation.CreatedAt })
            .HasDatabaseName("ix_reservations_deal_created_at");
        builder.HasIndex(reservation => reservation.ExpiresAt).HasDatabaseName("ix_reservations_held_expires_at")
            .HasFilter("status = 'Held'");
    }
}
