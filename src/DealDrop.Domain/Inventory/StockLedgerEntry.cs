using DealDrop.Domain.Common;

namespace DealDrop.Domain.Inventory;

public sealed class StockLedgerEntry
{
    private StockLedgerEntry(
        Guid id,
        Guid dealId,
        Guid? reservationId,
        Guid? actorUserId,
        ActorType actorType,
        StockMovementType movementType,
        InventoryDelta delta,
        string reason,
        DateTimeOffset now)
    {
        Id = DomainValidation.Id(id, nameof(id));
        DealId = DomainValidation.Id(dealId, nameof(dealId));
        DomainValidation.Actor(actorType, actorUserId);
        ValidateDelta(movementType, delta);

        var requiresReservation = movementType is StockMovementType.Reserve or StockMovementType.Cancel
            or StockMovementType.Expire or StockMovementType.Confirm;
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

        ReservationId = reservationId;
        ActorUserId = actorUserId;
        ActorType = actorType;
        MovementType = movementType;
        TotalDelta = delta.TotalDelta;
        AvailableDelta = delta.AvailableDelta;
        HeldDelta = delta.HeldDelta;
        SoldDelta = delta.SoldDelta;
        Reason = DomainValidation.Text(reason, nameof(reason));
        CreatedAt = DomainValidation.Utc(now);
    }

    public Guid Id { get; }
    public Guid DealId { get; }
    public Guid? ReservationId { get; }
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
        DateTimeOffset now) =>
        new(id, dealId, reservationId, actorUserId, actorType, movementType, delta, reason, now);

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
            _ => throw new ArgumentOutOfRangeException(nameof(movementType))
        };

        if (!isValid)
        {
            throw new ArgumentException("The stock deltas do not match the movement type.", nameof(delta));
        }
    }
}
