using DealDrop.Domain.Common;

namespace DealDrop.Domain.Reservations;

public sealed class ReservationStatusHistory
{
    private ReservationStatusHistory(
        Guid id,
        Guid reservationId,
        ReservationStatus? previousStatus,
        ReservationStatus newStatus,
        Guid? actorUserId,
        ActorType actorType,
        string reason,
        DateTimeOffset createdAt)
    {
        Id = id;
        ReservationId = reservationId;
        PreviousStatus = previousStatus;
        NewStatus = newStatus;
        ActorUserId = actorUserId;
        ActorType = actorType;
        Reason = reason;
        CreatedAt = createdAt;
    }

    public Guid Id { get; }
    public Guid ReservationId { get; }
    public ReservationStatus? PreviousStatus { get; }
    public ReservationStatus NewStatus { get; }
    public Guid? ActorUserId { get; }
    public ActorType ActorType { get; }
    public string Reason { get; }
    public DateTimeOffset CreatedAt { get; }

    public static ReservationStatusHistory Create(
        Guid id,
        Guid reservationId,
        ReservationStatus? previousStatus,
        ReservationStatus newStatus,
        Guid? actorUserId,
        ActorType actorType,
        string reason,
        DateTimeOffset createdAt)
    {
        DomainValidation.Id(id, nameof(id));
        DomainValidation.Id(reservationId, nameof(reservationId));
        DomainValidation.Actor(actorType, actorUserId);
        string validatedReason = DomainValidation.Text(reason, nameof(reason));

        bool isAllowed = (previousStatus, newStatus) switch
        {
            (null, ReservationStatus.Held) => true,
            (ReservationStatus.Held, ReservationStatus.PaymentPending or ReservationStatus.Cancelled or ReservationStatus.Expired) => true,
            (ReservationStatus.PaymentPending, ReservationStatus.Confirmed or ReservationStatus.Held or ReservationStatus.Expired) => true,
            _ => false,
        };
        if (!isAllowed)
        {
            throw new DomainRuleException("The reservation history entry must represent an allowed status change.");
        }

        return new ReservationStatusHistory(
            id,
            reservationId,
            previousStatus,
            newStatus,
            actorUserId,
            actorType,
            validatedReason,
            DomainValidation.Utc(createdAt));
    }
}
