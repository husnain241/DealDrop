using DealDrop.Domain.Common;
using DealDrop.Domain.Reservations;

namespace DealDrop.UnitTests.Reservations;

public sealed class ReservationStatusHistoryTests
{
    private static readonly Guid HistoryId = new("00000000-0000-0000-0000-000000000011");
    private static readonly Guid ReservationId = new("00000000-0000-0000-0000-000000000012");
    private static readonly Guid ActorId = new("00000000-0000-0000-0000-000000000013");
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 14, 0, 0, TimeSpan.FromHours(5));

    [Fact]
    public void InitialHistoryStartsWithHeldAndRecordsActorAndReason()
    {
        var history = ReservationStatusHistory.Create(
            HistoryId, ReservationId, null, ReservationStatus.Held, ActorId, ActorType.User, "Reserved", Now);

        Assert.Equal(HistoryId, history.Id);
        Assert.Equal(ReservationId, history.ReservationId);
        Assert.Null(history.PreviousStatus);
        Assert.Equal(ReservationStatus.Held, history.NewStatus);
        Assert.Equal<Guid?>(ActorId, history.ActorUserId);
        Assert.Equal(ActorType.User, history.ActorType);
        Assert.Equal("Reserved", history.Reason);
        Assert.Equal(Now, history.CreatedAt);
        Assert.Equal(TimeSpan.Zero, history.CreatedAt.Offset);
    }

    [Theory]
    [InlineData(ReservationStatus.Held, ReservationStatus.PaymentPending)]
    [InlineData(ReservationStatus.Held, ReservationStatus.Cancelled)]
    [InlineData(ReservationStatus.Held, ReservationStatus.Expired)]
    [InlineData(ReservationStatus.PaymentPending, ReservationStatus.Confirmed)]
    [InlineData(ReservationStatus.PaymentPending, ReservationStatus.Held)]
    [InlineData(ReservationStatus.PaymentPending, ReservationStatus.Expired)]
    public void HistoryRecordsSupportedTransitions(
        ReservationStatus previousStatus,
        ReservationStatus newStatus)
    {
        var history = ReservationStatusHistory.Create(
            HistoryId, ReservationId, previousStatus, newStatus, null, ActorType.System, "Status changed", Now);

        Assert.Equal<ReservationStatus?>(previousStatus, history.PreviousStatus);
        Assert.Equal(newStatus, history.NewStatus);
        Assert.Null(history.ActorUserId);
        Assert.Equal(ActorType.System, history.ActorType);
    }

    [Theory]
    [InlineData(null, ReservationStatus.Confirmed)]
    [InlineData(ReservationStatus.Held, ReservationStatus.Held)]
    [InlineData(ReservationStatus.Held, ReservationStatus.Confirmed)]
    [InlineData(ReservationStatus.PaymentPending, ReservationStatus.Cancelled)]
    [InlineData(ReservationStatus.Confirmed, ReservationStatus.Held)]
    [InlineData(ReservationStatus.Held, (ReservationStatus)99)]
    [InlineData((ReservationStatus)99, ReservationStatus.Held)]
    public void HistoryRejectsUnsupportedTransitions(ReservationStatus? previousStatus, ReservationStatus newStatus)
    {
        Assert.Throws<DomainRuleException>(() => ReservationStatusHistory.Create(
            HistoryId, ReservationId, previousStatus, newStatus, null, ActorType.System, "Status changed", Now));
    }

    [Fact]
    public void HistoryRequiresActorDetailsConsistentWithActorType()
    {
        Assert.ThrowsAny<ArgumentException>(() => ReservationStatusHistory.Create(
            HistoryId, ReservationId, null, ReservationStatus.Held, null, ActorType.User, "Reserved", Now));
        Assert.ThrowsAny<ArgumentException>(() => ReservationStatusHistory.Create(
            HistoryId, ReservationId, null, ReservationStatus.Held, Guid.Empty, ActorType.User, "Reserved", Now));
        Assert.ThrowsAny<ArgumentException>(() => ReservationStatusHistory.Create(
            HistoryId, ReservationId, null, ReservationStatus.Held, ActorId, ActorType.System, "Reserved", Now));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReservationStatusHistory.Create(
            HistoryId, ReservationId, null, ReservationStatus.Held, null, (ActorType)99, "Reserved", Now));
    }
}
