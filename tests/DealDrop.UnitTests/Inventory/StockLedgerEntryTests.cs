using DealDrop.Domain.Common;
using DealDrop.Domain.Inventory;

namespace DealDrop.UnitTests.Inventory;

public sealed class StockLedgerEntryTests
{
    private static readonly Guid EntryId = Guid.Parse("00000000-0000-0000-0000-000000000011");
    private static readonly Guid DealId = Guid.Parse("00000000-0000-0000-0000-000000000012");
    private static readonly Guid ReservationId = Guid.Parse("00000000-0000-0000-0000-000000000013");
    private static readonly Guid UserId = Guid.Parse("00000000-0000-0000-0000-000000000014");
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0)]
    [InlineData(12)]
    public void InitialStockEntryRecordsInitializationDelta(int quantity)
    {
        var (_, delta) = DealInventory.Initialize(DealId, quantity, Now);

        var entry = CreateEntry(StockMovementType.InitialStock, delta, reservationId: null);

        Assert.Equal(StockMovementType.InitialStock, entry.MovementType);
        Assert.Null(entry.ReservationId);
        Assert.Equal(quantity, entry.TotalDelta);
        Assert.Equal(quantity, entry.AvailableDelta);
        Assert.Equal(0, entry.HeldDelta);
        Assert.Equal(0, entry.SoldDelta);
    }

    [Theory]
    [InlineData(StockMovementType.Reserve, -3, 3, 0)]
    [InlineData(StockMovementType.Expire, 3, -3, 0)]
    [InlineData(StockMovementType.Cancel, 3, -3, 0)]
    [InlineData(StockMovementType.Confirm, 0, -3, 3)]
    public void ReservationMovementRecordsDeltaReferenceAndActor(
        StockMovementType movementType, int available, int held, int sold)
    {
        var entry = StockLedgerEntry.Create(EntryId, DealId, ReservationId, UserId, ActorType.User, movementType,
            new InventoryDelta(0, available, held, sold), "Reservation stock movement", Now.ToOffset(TimeSpan.FromHours(5)));

        Assert.Equal(EntryId, entry.Id);
        Assert.Equal(DealId, entry.DealId);
        Assert.Equal(ReservationId, entry.ReservationId);
        Assert.Equal(UserId, entry.ActorUserId);
        Assert.Equal(ActorType.User, entry.ActorType);
        Assert.Equal(movementType, entry.MovementType);
        Assert.Equal(0, entry.TotalDelta);
        Assert.Equal(available, entry.AvailableDelta);
        Assert.Equal(held, entry.HeldDelta);
        Assert.Equal(sold, entry.SoldDelta);
        Assert.Equal("Reservation stock movement", entry.Reason);
        Assert.Equal(Now, entry.CreatedAt);
        Assert.Equal(TimeSpan.Zero, entry.CreatedAt.Offset);
    }

    [Fact]
    public void RejectsUnbalancedMovementIncludingWhenAnIntSumWouldWrap()
    {
        Assert.Throws<ArgumentException>(() =>
            CreateEntry(StockMovementType.Reserve, new InventoryDelta(0, -4, 3, 0), ReservationId));
        Assert.Throws<ArgumentException>(() =>
            CreateEntry(StockMovementType.Adjustment,
                new InventoryDelta(int.MinValue, int.MaxValue, 1, 0), reservationId: null));
    }

    [Theory]
    [InlineData(StockMovementType.InitialStock, 3, 0, 3, 0)]
    [InlineData(StockMovementType.Reserve, 0, 3, -3, 0)]
    [InlineData(StockMovementType.Cancel, 0, -3, 3, 0)]
    [InlineData(StockMovementType.Expire, 0, 0, -3, 3)]
    [InlineData(StockMovementType.Confirm, 0, -3, 0, 3)]
    [InlineData(StockMovementType.Adjustment, 3, 0, 3, 0)]
    [InlineData(StockMovementType.Adjustment, int.MinValue, int.MinValue, 0, 0)]
    public void RejectsBalancedDeltasThatDoNotMatchMovement(
        StockMovementType movementType, int total, int available, int held, int sold)
    {
        var reservationId = movementType is StockMovementType.InitialStock or StockMovementType.Adjustment
            ? (Guid?)null
            : ReservationId;

        Assert.Throws<ArgumentException>(() =>
            CreateEntry(movementType, new InventoryDelta(total, available, held, sold), reservationId));
    }

    [Fact]
    public void RequiresReservationIdentifierForReservationMovement()
    {
        Assert.Throws<ArgumentException>(() =>
            CreateEntry(StockMovementType.Reserve, new InventoryDelta(0, -3, 3, 0), reservationId: null));
        Assert.Throws<ArgumentException>(() =>
            CreateEntry(StockMovementType.Adjustment, new InventoryDelta(3, 3, 0, 0), ReservationId));
    }

    [Fact]
    public void RejectsInconsistentActorInformation()
    {
        var delta = new InventoryDelta(3, 3, 0, 0);

        Assert.ThrowsAny<ArgumentException>(() => StockLedgerEntry.Create(EntryId, DealId, null, null,
            ActorType.User, StockMovementType.InitialStock, delta, "Missing user", Now));
        Assert.ThrowsAny<ArgumentException>(() => StockLedgerEntry.Create(EntryId, DealId, null, UserId,
            ActorType.System, StockMovementType.InitialStock, delta, "Unexpected user", Now));
    }

    private static StockLedgerEntry CreateEntry(
        StockMovementType movementType, InventoryDelta delta, Guid? reservationId) =>
        StockLedgerEntry.Create(EntryId, DealId, reservationId, null, ActorType.System, movementType,
            delta, "Stock movement", Now);
}
