using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Orders;
using DealDrop.Domain.Payments;
using DealDrop.Domain.Reservations;

namespace DealDrop.UnitTests.Orders;

public sealed class LatePaymentTests
{
    [Fact]
    public void Existing_hold_can_be_paid_after_deal_end_and_confirmed_after_hold_expiry()
    {
        var createdAt = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
        var goLiveAt = createdAt.AddMinutes(1);
        var endAt = goLiveAt.AddSeconds(10);
        var expiresAt = goLiveAt.AddSeconds(30);
        var managerId = Id(1);
        var customerId = Id(2);
        var deal = Deal.Create(
            Id(3),
            managerId,
            "Coffee",
            "One bag of coffee",
            "https://example.test/coffee",
            15m,
            10m,
            "USD",
            goLiveAt,
            endAt,
            1,
            30,
            createdAt);
        var (inventory, initialStock) = DealInventory.Initialize(deal.Id, 1, createdAt);
        deal.Schedule(createdAt);
        deal.RefreshStatus(inventory.AvailableStock, goLiveAt);
        var reservation = Reservation.Create(
            Id(4), deal.Id, customerId, 1, deal.DealPrice, deal.Currency, goLiveAt, expiresAt);
        var reserved = inventory.Reserve(reservation.Quantity, goLiveAt);
        deal.RefreshStatus(inventory.AvailableStock, goLiveAt);
        Assert.Equal(DealStatus.SoldOut, deal.Status);
        deal.RefreshStatus(inventory.AvailableStock, endAt);
        Assert.Equal(DealStatus.Ended, deal.Status);

        var claimedAt = endAt.AddSeconds(1);
        reservation.ClaimPayment(claimedAt);
        var attempt = PaymentAttempt.Create(
            Id(5), reservation.Id, "payment-key", reservation.TotalAmount, reservation.Currency,
            "0119", "timeout", claimedAt, claimedAt.AddSeconds(5));

        var timedOutAt = expiresAt.AddSeconds(1);
        attempt.RecordTimeout(timedOutAt, timedOutAt.AddSeconds(1));
        Assert.Equal(PaymentStatus.Pending, attempt.Status);
        Assert.Throws<DomainRuleException>(() => reservation.Expire(timedOutAt));
        Assert.Equal(1, inventory.HeldStock);

        var approvedAt = timedOutAt.AddSeconds(1);
        Assert.True(attempt.Approve(approvedAt, Id(6)));
        reservation.ConfirmPayment(approvedAt);
        var confirmed = inventory.Confirm(reservation.Quantity, approvedAt);
        var order = Order.Create(Id(7), reservation, attempt, approvedAt);
        StockLedgerEntry[] entries =
        [
            StockLedgerEntry.Create(Id(8), deal.Id, null, managerId, ActorType.User,
                StockMovementType.InitialStock, initialStock, "Initial stock", createdAt),
            StockLedgerEntry.Create(Id(9), deal.Id, reservation.Id, customerId, ActorType.User,
                StockMovementType.Reserve, reserved, "Hold created", goLiveAt),
            StockLedgerEntry.Create(Id(10), deal.Id, reservation.Id, null, ActorType.System,
                StockMovementType.Confirm, confirmed, "Payment approved", approvedAt),
        ];

        Assert.Equal(attempt.Amount, order.TotalAmount);
        Assert.Equal(0, inventory.HeldStock);
        Assert.Equal(1, inventory.SoldStock);
        Assert.Equal(inventory.TotalStock, entries.Sum(entry => entry.TotalDelta));
        Assert.Equal(inventory.AvailableStock, entries.Sum(entry => entry.AvailableDelta));
        Assert.Equal(inventory.HeldStock, entries.Sum(entry => entry.HeldDelta));
        Assert.Equal(inventory.SoldStock, entries.Sum(entry => entry.SoldDelta));
        Assert.False(attempt.Approve(approvedAt.AddSeconds(1), Id(6)));
    }

    private static Guid Id(int value) => new(value, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}
