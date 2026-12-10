using DealDrop.Application.Reservations;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Reservations;

namespace DealDrop.UnitTests.Reservations;

public sealed class ReservationServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ScheduledDealAcceptsAHoldExactlyAtStartWithoutWaitingForLifecyclePoll()
    {
        var (deal, inventory) = MakeScheduledDeal();
        var reservation = ReservationService.CreateHold(Guid.NewGuid(), deal, inventory, Guid.NewGuid(), 2, 0, Start);

        Assert.Equal(ReservationStatus.Held, reservation.Status);
        Assert.Equal(Start.AddSeconds(300), reservation.ExpiresAt);
        Assert.Equal(12.50m, reservation.UnitPrice);
        Assert.Equal("USD", reservation.Currency);
        Assert.Equal(DealStatus.Scheduled, deal.Status);
    }

    [Fact]
    public void DealStartIsInclusiveAndEndIsExclusive()
    {
        var (deal, inventory) = MakeScheduledDeal();
        foreach (var rejected in new[] { Start.AddTicks(-1), deal.EndAt })
        {
            var exception = Assert.Throws<ReservationException>(() =>
                ReservationService.CreateHold(Guid.NewGuid(), deal, inventory, Guid.NewGuid(), 1, 0, rejected));
            Assert.Equal("DEAL_NOT_LIVE", exception.Code);
        }
    }

    [Fact]
    public void CancelAtExpiryReturnsTheHoldExpiredConflictWithoutReleasingTheHold()
    {
        var (deal, inventory) = MakeScheduledDeal();
        var reservation = ReservationService.CreateHold(Guid.NewGuid(), deal, inventory, Guid.NewGuid(), 1, 0, Start);
        var exception = Assert.Throws<ReservationException>(() => ReservationService.CancelHold(reservation, reservation.ExpiresAt));
        Assert.Equal("HOLD_EXPIRED", exception.Code);
        Assert.Equal(ReservationStatus.Held, reservation.Status);

        ReservationService.CancelHold(reservation, reservation.ExpiresAt.AddTicks(-1));
        Assert.Equal(ReservationStatus.Cancelled, reservation.Status);
    }

    private static (Deal, DealInventory) MakeScheduledDeal()
    {
        var created = Start.AddHours(-1);
        var deal = Deal.Create(Guid.NewGuid(), Guid.NewGuid(), "Test", "Test deal", "https://example.test/product",
            20m, 12.50m, "USD", Start, Start.AddHours(1), 4, 300, created);
        deal.Schedule(created);
        return (deal, DealInventory.Initialize(deal.Id, 4, created).Inventory);
    }
}
