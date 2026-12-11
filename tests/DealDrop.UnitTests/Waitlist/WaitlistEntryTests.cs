using DealDrop.Domain.Common;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Waitlist;

namespace DealDrop.UnitTests.Waitlist;

public sealed class WaitlistEntryTests
{
    private static readonly DateTimeOffset JoinedAt = DateTimeOffset.UnixEpoch;
    private static readonly DateTimeOffset OfferedAt = JoinedAt.AddSeconds(30);
    private static readonly DateTimeOffset Deadline = OfferedAt.AddMinutes(5);

    [Fact]
    public void OfferExpiresAtExactDeadlineAndPreservesItsHistory()
    {
        var entry = Join();
        entry.Offer(OfferedAt, Deadline);

        Assert.True(entry.CanClaim(Deadline.AddTicks(-1)));
        Assert.False(entry.CanClaim(Deadline));
        Assert.Throws<DomainRuleException>(() => entry.Expire(Deadline.AddTicks(-1), WaitlistReason.OfferExpired));
        Assert.Throws<DomainRuleException>(() => entry.Claim(Guid.NewGuid(), Deadline));
        entry.Expire(Deadline, WaitlistReason.OfferExpired);

        Assert.Equal(WaitlistStatus.Expired, entry.Status);
        Assert.Equal(WaitlistReason.OfferExpired, entry.Reason);
        Assert.Equal(OfferedAt, entry.OfferedAt);
        Assert.Equal(Deadline, entry.UpdatedAt);
        Assert.Null(entry.ReservationId);
        Assert.Throws<DomainRuleException>(() => entry.Offer(Deadline, Deadline.AddMinutes(5)));
    }

    [Fact]
    public void ClaimIsTerminalAndRecordsExactlyOneReservation()
    {
        var entry = Join();
        var reservationId = Guid.NewGuid();
        entry.Offer(OfferedAt, Deadline);
        entry.Claim(reservationId, OfferedAt);

        Assert.Equal(WaitlistStatus.Claimed, entry.Status);
        Assert.Equal(reservationId, entry.ReservationId);
        Assert.Equal(OfferedAt, entry.ClaimedAt);
        Assert.Throws<DomainRuleException>(() => entry.Claim(Guid.NewGuid(), OfferedAt));
        Assert.Throws<DomainRuleException>(() => entry.Cancel(OfferedAt, WaitlistReason.OfferDeclined));
    }

    [Fact]
    public void ClaimLedgerReferencesBothRecordsWithZeroDeltas()
    {
        var entry = Join();
        var reservationId = Guid.NewGuid();
        var movement = StockLedgerEntry.Create(Guid.NewGuid(), entry.DealId, reservationId, entry.CustomerId,
            ActorType.User, StockMovementType.WaitlistClaim, default, "Offer claimed", OfferedAt, entry.Id);

        Assert.Equal(entry.Id, movement.WaitlistEntryId);
        Assert.Equal(reservationId, movement.ReservationId);
        Assert.Equal(0, movement.AvailableDelta);
        Assert.Equal(0, movement.HeldDelta);
        Assert.Throws<ArgumentException>(() => StockLedgerEntry.Create(Guid.NewGuid(), entry.DealId, reservationId,
            entry.CustomerId, ActorType.User, StockMovementType.WaitlistClaim, new(0, -1, 1, 0), "Invalid claim", OfferedAt, entry.Id));
    }

    private static WaitlistEntry Join() => WaitlistEntry.Join(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), JoinedAt);
}
