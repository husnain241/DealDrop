using System.Globalization;
using DealDrop.Domain.Common;
using DealDrop.Domain.Reservations;

namespace DealDrop.UnitTests.Reservations;

public sealed class ReservationTests
{
    private static readonly Guid ReservationId = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid DealId = new("00000000-0000-0000-0000-000000000002");
    private static readonly Guid CustomerId = new("00000000-0000-0000-0000-000000000003");
    private static readonly DateTimeOffset CreatedAt = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ExpiresAt = CreatedAt.AddMinutes(5);
    private static readonly DateTimeOffset ClaimedAt = ExpiresAt.AddSeconds(-30);

    [Fact]
    public void CreateStartsHeldAndSnapshotsPriceAndCurrency()
    {
        var reservation = Create();

        Assert.Equal(ReservationId, reservation.Id);
        Assert.Equal(DealId, reservation.DealId);
        Assert.Equal(CustomerId, reservation.CustomerId);
        Assert.Equal(3, reservation.Quantity);
        Assert.Equal(12.50m, reservation.UnitPrice);
        Assert.Equal(37.50m, reservation.TotalAmount);
        Assert.Equal("USD", reservation.Currency);
        Assert.Equal(CreatedAt, reservation.CreatedAt);
        Assert.Equal(ExpiresAt, reservation.ExpiresAt);
        AssertState(reservation, ReservationStatus.Held, CreatedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CreateRejectsNonPositiveQuantity(int quantity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(quantity: quantity));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.001")]
    [InlineData("10000000000000000.00")]
    public void CreateRejectsUnitPriceOutsideSupportedPrecision(string price)
    {
        var unitPrice = decimal.Parse(price, CultureInfo.InvariantCulture);

        Assert.ThrowsAny<ArgumentException>(() => Create(unitPrice: unitPrice));
    }

    [Fact]
    public void CreateRejectsTotalAboveMaximumEvenWhenUnitPriceIsValid()
    {
        const decimal maximumMoney = 9999999999999999.99m;

        Assert.Equal(maximumMoney, Create(quantity: 1, unitPrice: maximumMoney).TotalAmount);
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(quantity: 2, unitPrice: maximumMoney));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void CreateRejectsExpiryAtOrBeforeCreation(int expiryOffsetSeconds)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(expiresAt: CreatedAt.AddSeconds(expiryOffsetSeconds)));
    }

    [Fact]
    public void CreateAndTransitionsStoreUtcTimestamps()
    {
        var offset = TimeSpan.FromHours(5);
        var reservation = Create(createdAt: CreatedAt.ToOffset(offset), expiresAt: ExpiresAt.ToOffset(offset));
        reservation.Cancel(ClaimedAt.ToOffset(offset));

        Assert.Equal(TimeSpan.Zero, reservation.CreatedAt.Offset);
        Assert.Equal(TimeSpan.Zero, reservation.ExpiresAt.Offset);
        Assert.Equal(TimeSpan.Zero, reservation.UpdatedAt.Offset);
        Assert.Equal<TimeSpan?>(TimeSpan.Zero, reservation.CancelledAt?.Offset);
        AssertState(reservation, ReservationStatus.Cancelled, ClaimedAt, cancelledAt: ClaimedAt);
    }

    [Fact]
    public void HeldReservationCanClaimPaymentBeforeExpiry()
    {
        var reservation = Create();
        var now = ExpiresAt.AddTicks(-1);

        reservation.ClaimPayment(now);

        AssertState(reservation, ReservationStatus.PaymentPending, now);
        Assert.Equal(ExpiresAt, reservation.ExpiresAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void HeldReservationRejectsPaymentAtOrAfterExpiry(int secondsAfterExpiry)
    {
        var reservation = Create();

        Assert.Throws<DomainRuleException>(() => reservation.ClaimPayment(ExpiresAt.AddSeconds(secondsAfterExpiry)));
        AssertState(reservation, ReservationStatus.Held, CreatedAt);
    }

    [Fact]
    public void PendingPaymentCanBeConfirmedAfterOriginalExpiry()
    {
        var reservation = Create();
        var approvedAt = ExpiresAt.AddMinutes(2);
        reservation.ClaimPayment(ClaimedAt);

        reservation.ConfirmPayment(approvedAt);

        AssertState(reservation, ReservationStatus.Confirmed, approvedAt, confirmedAt: approvedAt);
        Assert.Equal(ExpiresAt, reservation.ExpiresAt);
    }

    [Fact]
    public void PendingReservationCannotClaimAgainCancelOrExpire()
    {
        var reservation = Create();
        reservation.ClaimPayment(ClaimedAt);

        Assert.Throws<DomainRuleException>(() => reservation.ClaimPayment(ClaimedAt.AddSeconds(1)));
        Assert.Throws<DomainRuleException>(() => reservation.Cancel(ClaimedAt.AddSeconds(1)));
        Assert.Throws<DomainRuleException>(() => reservation.Expire(ExpiresAt.AddSeconds(1)));

        AssertState(reservation, ReservationStatus.PaymentPending, ClaimedAt);
    }

    [Fact]
    public void DeclineBeforeExpiryReturnsToHeldAndKeepsTheOriginalDeadline()
    {
        var reservation = Create();
        var declinedAt = ExpiresAt.AddSeconds(-1);
        reservation.ClaimPayment(ClaimedAt);

        reservation.DeclinePayment(declinedAt);

        AssertState(reservation, ReservationStatus.Held, declinedAt);
        Assert.Equal(ExpiresAt, reservation.ExpiresAt);
        Assert.Throws<DomainRuleException>(() => reservation.ClaimPayment(ExpiresAt));
        AssertState(reservation, ReservationStatus.Held, declinedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void DeclineAtOrAfterExpiryExpiresReservation(int secondsAfterExpiry)
    {
        var reservation = Create();
        var declinedAt = ExpiresAt.AddSeconds(secondsAfterExpiry);
        reservation.ClaimPayment(ClaimedAt);

        reservation.DeclinePayment(declinedAt);

        AssertState(reservation, ReservationStatus.Expired, declinedAt, expiredAt: declinedAt);
        Assert.Equal(ExpiresAt, reservation.ExpiresAt);
    }

    [Fact]
    public void HeldReservationExpiresAtDeadlineAndRejectsEarlyExpiry()
    {
        var reservation = Create();

        Assert.Throws<DomainRuleException>(() => reservation.Expire(ExpiresAt.AddTicks(-1)));
        AssertState(reservation, ReservationStatus.Held, CreatedAt);

        reservation.Expire(ExpiresAt);
        AssertState(reservation, ReservationStatus.Expired, ExpiresAt, expiredAt: ExpiresAt);
    }

    [Fact]
    public void HeldReservationCanCancelBeforeExpiry()
    {
        var reservation = Create();
        var cancelledAt = ExpiresAt.AddTicks(-1);

        reservation.Cancel(cancelledAt);

        AssertState(reservation, ReservationStatus.Cancelled, cancelledAt, cancelledAt: cancelledAt);
    }

    [Fact]
    public void HeldReservationRejectsCancellationAtExpiry()
    {
        var reservation = Create();

        Assert.Throws<DomainRuleException>(() => reservation.Cancel(ExpiresAt));

        AssertState(reservation, ReservationStatus.Held, CreatedAt);
    }

    [Fact]
    public void BackdatedEventsLeaveReservationUnchanged()
    {
        var reservation = Create();
        Assert.Throws<DomainRuleException>(() => reservation.ClaimPayment(CreatedAt.AddTicks(-1)));
        AssertState(reservation, ReservationStatus.Held, CreatedAt);

        reservation.ClaimPayment(ClaimedAt);
        Assert.Throws<DomainRuleException>(() => reservation.ConfirmPayment(ClaimedAt.AddTicks(-1)));
        AssertState(reservation, ReservationStatus.PaymentPending, ClaimedAt);
    }

    [Theory]
    [InlineData(ReservationStatus.Confirmed)]
    [InlineData(ReservationStatus.Cancelled)]
    [InlineData(ReservationStatus.Expired)]
    public void TerminalStatesRejectEveryTransitionWithoutOverwritingTimestamps(ReservationStatus terminalStatus)
    {
        var reservation = Create();
        DateTimeOffset terminalAt;
        switch (terminalStatus)
        {
            case ReservationStatus.Confirmed:
                reservation.ClaimPayment(ClaimedAt);
                terminalAt = ExpiresAt.AddSeconds(1);
                reservation.ConfirmPayment(terminalAt);
                break;
            case ReservationStatus.Cancelled:
                terminalAt = ClaimedAt;
                reservation.Cancel(terminalAt);
                break;
            default:
                terminalAt = ExpiresAt;
                reservation.Expire(terminalAt);
                break;
        }

        var retryAt = terminalAt.AddSeconds(1);
        Assert.Throws<DomainRuleException>(() => reservation.ClaimPayment(retryAt));
        Assert.Throws<DomainRuleException>(() => reservation.ConfirmPayment(retryAt));
        Assert.Throws<DomainRuleException>(() => reservation.DeclinePayment(retryAt));
        Assert.Throws<DomainRuleException>(() => reservation.Cancel(retryAt));
        Assert.Throws<DomainRuleException>(() => reservation.Expire(retryAt));

        AssertState(
            reservation,
            terminalStatus,
            terminalAt,
            confirmedAt: terminalStatus == ReservationStatus.Confirmed ? terminalAt : null,
            cancelledAt: terminalStatus == ReservationStatus.Cancelled ? terminalAt : null,
            expiredAt: terminalStatus == ReservationStatus.Expired ? terminalAt : null);
    }

    private static Reservation Create(
        int quantity = 3,
        decimal unitPrice = 12.50m,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? expiresAt = null) =>
        Reservation.Create(
            ReservationId,
            DealId,
            CustomerId,
            quantity,
            unitPrice,
            "USD",
            createdAt ?? CreatedAt,
            expiresAt ?? ExpiresAt);

    private static void AssertState(
        Reservation reservation,
        ReservationStatus status,
        DateTimeOffset updatedAt,
        DateTimeOffset? confirmedAt = null,
        DateTimeOffset? cancelledAt = null,
        DateTimeOffset? expiredAt = null)
    {
        Assert.Equal(status, reservation.Status);
        Assert.Equal(updatedAt, reservation.UpdatedAt);
        Assert.Equal(confirmedAt, reservation.ConfirmedAt);
        Assert.Equal(cancelledAt, reservation.CancelledAt);
        Assert.Equal(expiredAt, reservation.ExpiredAt);
    }
}
