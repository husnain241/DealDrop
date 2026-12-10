using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Reservations;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.Infrastructure.Persistence.Configurations;

internal sealed class StockLedgerEntryConfiguration : IEntityTypeConfiguration<StockLedgerEntry>
{
    public void Configure(EntityTypeBuilder<StockLedgerEntry> builder)
    {
        builder.ToTable("stock_ledger", table =>
        {
            table.HasCheckConstraint("ck_stock_ledger_balance",
                "total_delta = available_delta::bigint + held_delta + sold_delta");
            table.HasCheckConstraint("ck_stock_ledger_actor",
                "(actor_type = 'User' AND actor_user_id IS NOT NULL) OR (actor_type = 'System' AND actor_user_id IS NULL)");
            table.HasCheckConstraint("ck_stock_ledger_movement_type",
                "movement_type IN ('InitialStock', 'Reserve', 'Cancel', 'Expire', 'Confirm', 'Adjustment')");
        });
        builder.HasKey(entry => entry.Id).HasName("pk_stock_ledger");

        builder.Property(entry => entry.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(entry => entry.DealId).HasColumnName("deal_id").HasColumnType("uuid");
        builder.Property(entry => entry.ReservationId).HasColumnName("reservation_id").HasColumnType("uuid").IsRequired(false);
        builder.Property(entry => entry.ActorUserId).HasColumnName("actor_user_id").HasColumnType("uuid").IsRequired(false);
        builder.Property(entry => entry.ActorType).HasColumnName("actor_type")
            .HasConversion<string>().HasMaxLength(6).IsRequired();
        builder.Property(entry => entry.MovementType).HasColumnName("movement_type")
            .HasConversion<string>().HasMaxLength(12).IsRequired();
        builder.Property(entry => entry.TotalDelta).HasColumnName("total_delta").IsRequired();
        builder.Property(entry => entry.AvailableDelta).HasColumnName("available_delta").IsRequired();
        builder.Property(entry => entry.HeldDelta).HasColumnName("held_delta").IsRequired();
        builder.Property(entry => entry.SoldDelta).HasColumnName("sold_delta").IsRequired();
        builder.Property(entry => entry.Reason).HasColumnName("reason").IsRequired();
        builder.Property(entry => entry.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();

        builder.HasOne<Deal>().WithMany().HasForeignKey(entry => entry.DealId)
            .HasConstraintName("fk_stock_ledger_deals").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Reservation>().WithMany().HasForeignKey(entry => new { entry.DealId, entry.ReservationId })
            .HasPrincipalKey(reservation => new { reservation.DealId, reservation.Id })
            .HasConstraintName("fk_stock_ledger_reservation_and_deal").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<DealDropUser>().WithMany().HasForeignKey(entry => entry.ActorUserId)
            .HasConstraintName("fk_stock_ledger_actor").OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(entry => new { entry.DealId, entry.CreatedAt }).HasDatabaseName("ix_stock_ledger_deal_created_at");
        builder.HasIndex(entry => new { entry.DealId, entry.ReservationId }).HasDatabaseName("ix_stock_ledger_deal_reservation");
        builder.HasIndex(entry => entry.ActorUserId).HasDatabaseName("ix_stock_ledger_actor");
    }
}
