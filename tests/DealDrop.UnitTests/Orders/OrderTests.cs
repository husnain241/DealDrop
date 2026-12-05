using DealDrop.Domain.Common;
using DealDrop.Domain.Orders;
using DealDrop.Domain.Payments;
using DealDrop.Domain.Reservations;

namespace DealDrop.UnitTests.Orders;

public sealed class OrderTests
{
    private static readonly Guid OrderId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid ReservationId = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid DealId = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly Guid CustomerId = Guid.Parse("00000000-0000-0000-0000-000000000004");
    private static readonly Guid PaymentAttemptId = Guid.Parse("00000000-0000-0000-0000-000000000005");
    private static readonly DateTimeOffset ReservedAt = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset PaidAt = ReservedAt.AddMinutes(1);

    [Fact]
    public void Create_CapturesAConfirmedPurchase()
    {
        var reservation = ConfirmReservation();
        var payment = ApprovePayment();

        var order = Order.Create(OrderId, reservation, payment, PaidAt.ToOffset(TimeSpan.FromHours(5)));

        Assert.Equal(OrderId, order.Id);
        Assert.Equal(reservation.Id, order.ReservationId);
        Assert.Equal(payment.Id, order.PaymentAttemptId);
        Assert.Equal(25.50m, order.TotalAmount);
        Assert.Equal("USD", order.Currency);
        Assert.Equal(PaidAt, order.CreatedAt);
        Assert.Equal(TimeSpan.Zero, order.CreatedAt.Offset);
    }

    [Fact]
    public void Create_RejectsAnUnconfirmedReservation()
    {
        var reservation = CreateReservation();
        var payment = ApprovePayment();

        Assert.Throws<DomainRuleException>(() => Order.Create(OrderId, reservation, payment, PaidAt));
    }

    [Fact]
    public void Create_RejectsADeclinedPayment()
    {
        var reservation = ConfirmReservation();
        var payment = CreatePayment();
        payment.Decline(PaidAt);

        Assert.Throws<DomainRuleException>(() => Order.Create(OrderId, reservation, payment, PaidAt));
    }

    [Fact]
    public void Create_RejectsPaymentFromAnotherReservation()
    {
        var reservation = ConfirmReservation();
        var payment = ApprovePayment(reservationId: CustomerId);

        Assert.Throws<DomainRuleException>(() => Order.Create(OrderId, reservation, payment, PaidAt));
    }

    [Fact]
    public void Create_RejectsAPaymentWithTheWrongAmount()
    {
        var reservation = ConfirmReservation();
        var payment = ApprovePayment(amount: 12.75m);

        Assert.Throws<DomainRuleException>(() => Order.Create(OrderId, reservation, payment, PaidAt));
    }

    [Fact]
    public void Create_RejectsAPaymentWithTheWrongCurrency()
    {
        var reservation = ConfirmReservation();
        var payment = ApprovePayment(currency: "EUR");

        Assert.Throws<DomainRuleException>(() => Order.Create(OrderId, reservation, payment, PaidAt));
    }

    [Fact]
    public void Create_RejectsEmptyOrderIdentifier()
    {
        var reservation = ConfirmReservation();
        var payment = ApprovePayment();

        Assert.Throws<ArgumentException>(() => Order.Create(Guid.Empty, reservation, payment, PaidAt));
    }

    [Fact]
    public void Create_RejectsATimestampBeforePaymentCompletion()
    {
        var reservation = ConfirmReservation();
        var payment = CreatePayment();
        payment.Approve(PaidAt.AddSeconds(1));

        Assert.Throws<DomainRuleException>(() => Order.Create(OrderId, reservation, payment, PaidAt));
    }

    private static Reservation CreateReservation() =>
        Reservation.Create(ReservationId, DealId, CustomerId, 2, 12.75m, "USD", ReservedAt, ReservedAt.AddMinutes(5));

    private static Reservation ConfirmReservation()
    {
        var reservation = CreateReservation();
        reservation.ClaimPayment(ReservedAt.AddSeconds(5));
        reservation.ConfirmPayment(PaidAt);
        return reservation;
    }

    private static PaymentAttempt CreatePayment(Guid? reservationId = null, decimal amount = 25.50m, string currency = "USD") =>
        PaymentAttempt.Create(
            PaymentAttemptId, reservationId ?? ReservationId, "provider-key", amount, currency, null, "success",
            ReservedAt.AddSeconds(5), PaidAt);

    private static PaymentAttempt ApprovePayment(Guid? reservationId = null, decimal amount = 25.50m, string currency = "USD")
    {
        var payment = CreatePayment(reservationId, amount, currency);
        payment.Approve(PaidAt);
        return payment;
    }
}
