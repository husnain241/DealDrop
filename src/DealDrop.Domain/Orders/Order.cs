using DealDrop.Domain.Common;
using DealDrop.Domain.Payments;
using DealDrop.Domain.Reservations;

namespace DealDrop.Domain.Orders;

public sealed class Order
{
    private Order(Guid id, Guid reservationId, Guid paymentAttemptId, decimal totalAmount, string currency, DateTimeOffset createdAt)
    {
        Id = id;
        ReservationId = reservationId;
        PaymentAttemptId = paymentAttemptId;
        TotalAmount = totalAmount;
        Currency = currency;
        CreatedAt = createdAt;
    }

    public Guid Id { get; }
    public Guid ReservationId { get; }
    public Guid PaymentAttemptId { get; }
    public decimal TotalAmount { get; }
    public string Currency { get; }
    public DateTimeOffset CreatedAt { get; }

    public static Order Create(Guid id, Reservation reservation, PaymentAttempt paymentAttempt, DateTimeOffset createdAt)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentNullException.ThrowIfNull(paymentAttempt);
        id = DomainValidation.Id(id, nameof(id));

        if (reservation.Status != ReservationStatus.Confirmed || reservation.ConfirmedAt is not { } confirmedAt)
        {
            throw new DomainRuleException("An order requires a confirmed reservation.");
        }

        if (paymentAttempt.Status != PaymentStatus.Approved || paymentAttempt.CompletedAt is not { } completedAt)
        {
            throw new DomainRuleException("An order requires an approved payment.");
        }

        if (paymentAttempt.ReservationId != reservation.Id)
        {
            throw new DomainRuleException("The payment attempt must belong to the reservation.");
        }

        var totalAmount = DomainValidation.Money(reservation.TotalAmount, nameof(reservation));
        if (paymentAttempt.Amount != totalAmount || paymentAttempt.Currency != reservation.Currency)
        {
            throw new DomainRuleException("The payment amount and currency must match the reservation.");
        }

        createdAt = DomainValidation.EventTime(createdAt, confirmedAt, nameof(createdAt));
        createdAt = DomainValidation.EventTime(createdAt, completedAt, nameof(createdAt));
        return new Order(id, reservation.Id, paymentAttempt.Id, totalAmount, reservation.Currency, createdAt);
    }
}
