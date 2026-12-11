using DealDrop.Domain.Common;

namespace DealDrop.Domain.Inventory;

public sealed class StockLedgerEntry
{
    private StockLedgerEntry(
        Guid id,
        Guid dealId,
        Guid? reservationId,
        Guid? waitlistEntryId,
        Guid? actorUserId,
        ActorType actorType,
        StockMovementType movementType,
        int totalDelta,
        int availableDelta,
        int heldDelta,
        int soldDelta,
        string reason,
        DateTimeOffset createdAt)
    {
        Id = id;
        DealId = dealId;
        ReservationId = reservationId;
        WaitlistEntryId = waitlistEntryId;
        ActorUserId = actorUserId;
        ActorType = actorType;
        MovementType = movementType;
        TotalDelta = totalDelta;
        AvailableDelta = availableDelta;
        HeldDelta = heldDelta;
        SoldDelta = soldDelta;
        Reason = reason;
        CreatedAt = createdAt;
    }

    public Guid Id { get; }
    public Guid DealId { get; }
    public Guid? ReservationId { get; }
    public Guid? WaitlistEntryId { get; }
    public Guid? ActorUserId { get; }
    public ActorType ActorType { get; }
    public StockMovementType MovementType { get; }
    public int TotalDelta { get; }
    public int AvailableDelta { get; }
    public int HeldDelta { get; }
    public int SoldDelta { get; }
    public string Reason { get; }
    public DateTimeOffset CreatedAt { get; }

    public static StockLedgerEntry Create(
        Guid id,
        Guid dealId,
        Guid? reservationId,
        Guid? actorUserId,
        ActorType actorType,
        StockMovementType movementType,
        InventoryDelta delta,
        string reason,
        DateTimeOffset now,
        Guid? waitlistEntryId = null)
    {
        DomainValidation.Id(id, nameof(id));
        DomainValidation.Id(dealId, nameof(dealId));
        DomainValidation.Actor(actorType, actorUserId);
        ValidateDelta(movementType, delta);

        var requiresReservation = movementType is StockMovementType.Reserve or StockMovementType.Cancel
            or StockMovementType.Expire or StockMovementType.Confirm or StockMovementType.WaitlistClaim;
        var requiresOffer = movementType is StockMovementType.WaitlistOffer or StockMovementType.WaitlistRelease
            or StockMovementType.WaitlistClaim;
        if (requiresOffer != waitlistEntryId.HasValue)
        {
            throw new ArgumentException("The waitlist reference does not match the movement type.", nameof(waitlistEntryId));
        }
        if (waitlistEntryId is { } offerId)
        {
            DomainValidation.Id(offerId, nameof(waitlistEntryId));
        }
        if (requiresReservation && reservationId is null)
        {
            throw new ArgumentException("This movement requires a reservation identifier.", nameof(reservationId));
        }

        if (reservationId is { } linkedId)
        {
            if (!requiresReservation)
            {
                throw new ArgumentException("This movement cannot reference a reservation.", nameof(reservationId));
            }

            DomainValidation.Id(linkedId, nameof(reservationId));
        }

        return new StockLedgerEntry(
            id, dealId, reservationId, waitlistEntryId, actorUserId, actorType, movementType,
            delta.TotalDelta, delta.AvailableDelta, delta.HeldDelta, delta.SoldDelta,
            DomainValidation.Text(reason, nameof(reason)), DomainValidation.Utc(now));
    }

    private static void ValidateDelta(StockMovementType movementType, InventoryDelta delta)
    {
        var (total, available, held, sold) = delta;
        if (total != (long)available + held + sold)
        {
            throw new ArgumentException("The stock deltas do not balance.", nameof(delta));
        }

        var isValid = movementType switch
        {
            StockMovementType.InitialStock => total >= 0 && available == total && held == 0 && sold == 0,
            StockMovementType.Reserve => total == 0 && available < 0 && held > 0 && sold == 0,
            StockMovementType.Cancel or StockMovementType.Expire =>
                total == 0 && available > 0 && held < 0 && sold == 0,
            StockMovementType.Confirm => total == 0 && available == 0 && held < 0 && sold > 0,
            StockMovementType.Adjustment =>
                total != 0 && total != int.MinValue && available == total && held == 0 && sold == 0,
            StockMovementType.WaitlistOffer => delta == new InventoryDelta(0, -1, 1, 0),
            StockMovementType.WaitlistRelease => delta == new InventoryDelta(0, 1, -1, 0),
            StockMovementType.WaitlistClaim => delta == new InventoryDelta(0, 0, 0, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(movementType))
        };

        if (!isValid)
        {
            throw new ArgumentException("The stock deltas do not match the movement type.", nameof(delta));
        }
    }
}
