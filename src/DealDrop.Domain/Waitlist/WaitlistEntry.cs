using DealDrop.Domain.Common;

namespace DealDrop.Domain.Waitlist;

public enum WaitlistStatus { Waiting, Offered, Claimed, Expired, Cancelled }

public enum WaitlistReason { CustomerIneligible, CustomerLimitReached, DealEnded, OfferExpired, LeftWaitlist, OfferDeclined }

public sealed class WaitlistEntry
{
    private WaitlistEntry(Guid id, Guid dealId, Guid customerId, DateTimeOffset createdAt)
    {
        Id = id;
        DealId = dealId;
        CustomerId = customerId;
        CreatedAt = createdAt;
        UpdatedAt = createdAt;
    }

    public Guid Id { get; }
    public Guid DealId { get; }
    public Guid CustomerId { get; }
    public long QueueSequence { get; private set; }
    public WaitlistStatus Status { get; private set; } = WaitlistStatus.Waiting;
    public DateTimeOffset CreatedAt { get; }
    public DateTimeOffset? OfferedAt { get; private set; }
    public DateTimeOffset? OfferExpiresAt { get; private set; }
    public DateTimeOffset? ClaimedAt { get; private set; }
    public Guid? ReservationId { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public WaitlistReason? Reason { get; private set; }

    public static WaitlistEntry Join(Guid id, Guid dealId, Guid customerId, DateTimeOffset now) => new(
        DomainValidation.Id(id, nameof(id)), DomainValidation.Id(dealId, nameof(dealId)),
        DomainValidation.Id(customerId, nameof(customerId)), DomainValidation.Utc(now));

    public void Offer(DateTimeOffset now, DateTimeOffset expiresAt)
    {
        if (Status != WaitlistStatus.Waiting || expiresAt <= now)
            throw new DomainRuleException("Only a waiting entry can receive an offer with a future deadline.");

        UpdatedAt = DomainValidation.EventTime(now, UpdatedAt, nameof(now));
        OfferedAt = UpdatedAt;
        OfferExpiresAt = DomainValidation.Utc(expiresAt);
        Status = WaitlistStatus.Offered;
    }

    public bool CanClaim(DateTimeOffset now) => Status == WaitlistStatus.Offered && now >= OfferedAt && now < OfferExpiresAt;

    public void Claim(Guid reservationId, DateTimeOffset now)
    {
        if (!CanClaim(now))
            throw new DomainRuleException("Only an unexpired offer can be claimed.");

        var validReservationId = DomainValidation.Id(reservationId, nameof(reservationId));
        UpdatedAt = DomainValidation.EventTime(now, UpdatedAt, nameof(now));
        ReservationId = validReservationId;
        ClaimedAt = UpdatedAt;
        Status = WaitlistStatus.Claimed;
    }

    public void Expire(DateTimeOffset now, WaitlistReason reason)
    {
        if (Status != WaitlistStatus.Offered || now < OfferExpiresAt)
            throw new DomainRuleException("Only an offer past its deadline can expire.");
        if (reason is not (WaitlistReason.OfferExpired or WaitlistReason.DealEnded))
            throw new ArgumentOutOfRangeException(nameof(reason));

        UpdatedAt = DomainValidation.EventTime(now, UpdatedAt, nameof(now));
        Status = WaitlistStatus.Expired;
        Reason = reason;
    }

    public void Cancel(DateTimeOffset now, WaitlistReason reason)
    {
        if (Status is not (WaitlistStatus.Waiting or WaitlistStatus.Offered))
            throw new DomainRuleException("Only a waiting entry or an outstanding offer can be cancelled.");
        if (reason is not (WaitlistReason.CustomerIneligible or WaitlistReason.CustomerLimitReached or WaitlistReason.DealEnded
                or WaitlistReason.LeftWaitlist or WaitlistReason.OfferDeclined))
            throw new ArgumentOutOfRangeException(nameof(reason));

        UpdatedAt = DomainValidation.EventTime(now, UpdatedAt, nameof(now));
        Status = WaitlistStatus.Cancelled;
        Reason = reason;
    }
}
