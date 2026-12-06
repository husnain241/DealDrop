using DealDrop.Domain.Orders;
using DealDrop.Domain.Payments;
using DealDrop.Domain.Reservations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DealDrop.Infrastructure.Persistence.Configurations;

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders", table =>
        {
            table.HasCheckConstraint("ck_orders_total_amount", "total_amount > 0 AND total_amount <> 'NaN'::numeric");
            table.HasCheckConstraint("ck_orders_currency", """currency COLLATE "C" ~ '^[A-Z]{3}$'""");
        });
        builder.HasKey(order => order.Id).HasName("pk_orders");

        builder.Property(order => order.Id).HasColumnName("id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(order => order.ReservationId).HasColumnName("reservation_id").HasColumnType("uuid");
        builder.Property(order => order.PaymentAttemptId).HasColumnName("payment_attempt_id").HasColumnType("uuid");
        builder.Property(order => order.TotalAmount).HasColumnName("total_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(order => order.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
        builder.Property(order => order.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz").IsRequired();

        builder.HasOne<Reservation>().WithOne().HasForeignKey<Order>(order => order.ReservationId)
            .HasConstraintName("fk_orders_reservations").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PaymentAttempt>().WithMany()
            .HasForeignKey(order => new { order.ReservationId, order.PaymentAttemptId })
            .HasPrincipalKey(attempt => new { attempt.ReservationId, attempt.Id })
            .HasConstraintName("fk_orders_payment_attempt_and_reservation").OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(order => order.ReservationId).HasDatabaseName("ux_orders_reservation_id").IsUnique();
        builder.HasIndex(order => order.PaymentAttemptId).HasDatabaseName("ux_orders_payment_attempt_id").IsUnique();
    }
}
