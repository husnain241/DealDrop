using System.Text.Json;
using DealDrop.Application.Accounts;
using DealDrop.Application.Payments;
using DealDrop.Application.Reservations;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Orders;
using DealDrop.Domain.Payments;
using DealDrop.Domain.Reservations;
using DealDrop.Infrastructure.Persistence;
using DealDrop.Infrastructure.Persistence.Models;
using DealDrop.Infrastructure.Waitlist;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DealDrop.Infrastructure.Payments;

internal sealed class PostgresPaymentStore(DealDropDbContext database, IOptions<PaymentOptions> options,
    ILogger<PostgresPaymentStore> logger, WaitlistAllocation waitlist) : IPaymentStore
{
    private const string Operation = "Pay";

    public Task<PaymentClaim> ClaimAsync(Guid id, ActiveSession actor, string key, string fingerprint,
        string scenario, string lastFour, CancellationToken cancellationToken) =>
        database.InTransactionAsync(logger, async () =>
        {
            var record = await database.ClaimKeyAsync(actor.User.Id, Operation, key, fingerprint, cancellationToken);
            var dealId = await OwnedReservations(actor.User.Id).Where(reservation => reservation.Id == id)
                .Select(reservation => (Guid?)reservation.DealId).SingleOrDefaultAsync(cancellationToken)
                ?? throw ReservationException.Missing();

            if (record.PaymentAttemptId is { } existing)
            {
                await database.RequireCustomerAsync(actor, cancellationToken);
                if (record.ReservationId != id || !string.Equals(record.RequestFingerprint, fingerprint, StringComparison.Ordinal))
                {
                    throw ReservationException.Conflict("IDEMPOTENCY_CONFLICT", "The key was already used for another payment request.");
                }
                return new PaymentClaim(existing, null, ReadReplay(record));
            }

            _ = await database.LockDealAsync(dealId, skipLocked: false, cancellationToken)
                ?? throw ReservationException.Missing();
            var reservation = await database.LockReservationAsync(dealId, id, skipLocked: false, cancellationToken);
            if (reservation is null || reservation.CustomerId != actor.User.Id)
            {
                throw ReservationException.Missing();
            }
            var now = await database.RequireCustomerAsync(actor, cancellationToken);
            CheckEligibility(reservation, now);
            var attempt = PaymentAttempt.Create(Guid.NewGuid(), reservation.Id, Guid.NewGuid().ToString("N"),
                reservation.TotalAmount, reservation.Currency, lastFour, scenario, now,
                now.AddSeconds(options.Value.TimeoutSeconds + options.Value.PollSeconds));
            database.PaymentAttempts.Add(attempt);
            reservation.ClaimPayment(now);
            database.AppendReservationHistory(reservation, ReservationStatus.Held, actor.User.Id, "Customer started payment", now);
            record.ReservationId = reservation.Id;
            record.PaymentAttemptId = attempt.Id;
            return new PaymentClaim(attempt.Id, ToProviderPayment(attempt), null);
        }, cancellationToken);

    public Task<PaymentReceipt> PublishAsync(ActiveSession actor, string key, bool uncertain, string traceId,
        CancellationToken cancellationToken) =>
        database.InTransactionAsync(logger, async () =>
        {
            var record = await database.LockKeyAsync(actor.User.Id, Operation, key, cancellationToken);
            await database.RequireCustomerAsync(actor, cancellationToken);
            var replay = ReadReplay(record);
            if (replay is not null)
            {
                return replay;
            }

            var attempt = await OwnedPayments(actor.User.Id).SingleAsync(item => item.Id == record.PaymentAttemptId,
                cancellationToken);
            var payment = ToPaymentDto(attempt);
            var statusCode = uncertain ? 202 : attempt.Status switch
            {
                PaymentStatus.Approved => 200,
                PaymentStatus.Declined => 422,
                _ => 202
            };
            if (statusCode == 202)
            {
                payment = payment with { Status = nameof(PaymentStatus.Pending), CompletedAt = null };
            }
            var receipt = new PaymentReceipt(statusCode, payment, traceId);
            record.ResponseStatus = statusCode;
            record.ResponseBody = JsonSerializer.Serialize(receipt, JsonSerializerOptions.Web);
            return receipt;
        }, cancellationToken);

    public Task<bool> FinalizeAsync(Guid attemptId, ChargeResult charge, CancellationToken cancellationToken) =>
        database.InTransactionAsync(logger, async () =>
        {
            var locked = await LockAttemptAsync(attemptId, skipLocked: false, cancellationToken);
            if (locked is null || locked.Attempt.Status != PaymentStatus.Pending)
            {
                return false;
            }

            var (deal, reservation, attempt) = locked;
            var now = await database.DatabaseTimeAsync(cancellationToken);
            if (charge.Status == nameof(PaymentStatus.Approved))
            {
                var inventory = await database.ReadInventoryAsync(deal.Id, cancellationToken);
                attempt.Approve(now, charge.Id);
                reservation.ConfirmPayment(now);
                database.Orders.Add(Order.Create(Guid.NewGuid(), reservation, attempt, now));
                database.AppendReservationMovement(deal, inventory, reservation, ReservationStatus.PaymentPending,
                    StockMovementType.Confirm, inventory.Confirm(reservation.Quantity, now), null, "Payment approved", now);
                return true;
            }
            if (charge.Status != nameof(PaymentStatus.Declined))
            {
                return false;
            }

            attempt.Decline(now, charge.Id, "Provider declined the payment");
            reservation.DeclinePayment(now);
            if (reservation.Status == ReservationStatus.Expired)
            {
                var inventory = await database.ReadInventoryAsync(deal.Id, cancellationToken);
                database.AppendReservationMovement(deal, inventory, reservation, ReservationStatus.PaymentPending,
                    StockMovementType.Expire, inventory.Release(reservation.Quantity, now), null,
                    "Payment declined after the hold expired", now);
                await waitlist.AfterReleaseAsync(deal, inventory, cancellationToken);
            }
            else
            {
                database.AppendReservationHistory(reservation, ReservationStatus.PaymentPending, null, "Payment declined", now);
            }
            return true;
        }, cancellationToken);

    public async Task<IReadOnlyList<Guid>> FindDueAsync(CancellationToken cancellationToken)
    {
        var now = await database.DatabaseTimeAsync(cancellationToken);
        return await database.PaymentAttempts.AsNoTracking()
            .Where(attempt => attempt.Status == PaymentStatus.Pending && attempt.NextReconciliationAt <= now)
            .OrderBy(attempt => attempt.NextReconciliationAt).ThenBy(attempt => attempt.Id)
            .Select(attempt => attempt.Id).Take(options.Value.BatchSize).ToListAsync(cancellationToken);
    }

    public Task<PaymentReconciliationLease?> LeaseAsync(Guid attemptId, CancellationToken cancellationToken) =>
        database.InTransactionAsync(logger, async () =>
        {
            var locked = await LockAttemptAsync(attemptId, skipLocked: true, cancellationToken);
            if (locked?.Attempt.Status != PaymentStatus.Pending)
            {
                return null;
            }
            var now = await database.DatabaseTimeAsync(cancellationToken);
            var attempt = locked.Attempt;
            if (attempt.NextReconciliationAt > now)
            {
                return null;
            }

            var settings = options.Value;
            var delay = Math.Min(settings.MaxBackoffSeconds, settings.PollSeconds * (1 << Math.Min(attempt.ReconciliationAttempts, 12)));
            var previouslyPendingFor = attempt.UpdatedAt - attempt.CreatedAt;
            // Leave time for a lookup and optional resubmission before another worker can lease the attempt.
            var next = now.AddSeconds(delay + 2 * settings.TimeoutSeconds);
            if (attempt.ReconciliationAttempts < int.MaxValue)
            {
                attempt.RecordReconciliationAttempt(now, next);
            }
            else
            {
                attempt.RecordTimeout(now, next);
            }
            return new PaymentReconciliationLease(ToProviderPayment(attempt), attempt.ReconciliationAttempts,
                now - attempt.CreatedAt, previouslyPendingFor);
        }, cancellationToken);

    public async Task<PaymentDto> GetPaymentAsync(Guid id, Guid customerId, CancellationToken cancellationToken) =>
        ToPaymentDto(await OwnedPayments(customerId).SingleOrDefaultAsync(item => item.Id == id, cancellationToken)
            ?? throw PaymentResourceMissing());

    public async Task<ReservationPage<PaymentDto>> ListPaymentsAsync(Guid reservationId, Guid customerId,
        ReservationPaging paging, CancellationToken cancellationToken)
    {
        if (!await OwnedReservations(customerId).AnyAsync(item => item.Id == reservationId, cancellationToken))
        {
            throw ReservationException.Missing();
        }
        var query = OwnedPayments(customerId).Where(item => item.ReservationId == reservationId);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(item => item.CreatedAt).ThenBy(item => item.Id)
            .Skip(paging.Offset).Take(paging.PageSize).ToListAsync(cancellationToken);
        return new(rows.Select(ToPaymentDto).ToArray(), paging.Page, paging.PageSize, total);
    }

    public async Task<OrderDto> GetOrderAsync(Guid id, Guid customerId, CancellationToken cancellationToken) =>
        (await OwnedOrders(customerId).SingleOrDefaultAsync(item => item.Order.Id == id, cancellationToken)
            ?? throw PaymentResourceMissing()).ToDto();

    public async Task<ReservationPage<OrderDto>> ListOrdersAsync(Guid customerId, ReservationPaging paging,
        CancellationToken cancellationToken)
    {
        var query = OwnedOrders(customerId);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query.OrderByDescending(item => item.Order.CreatedAt).ThenBy(item => item.Order.Id)
            .Skip(paging.Offset).Take(paging.PageSize).ToListAsync(cancellationToken);
        return new(rows.Select(row => row.ToDto()).ToArray(), paging.Page, paging.PageSize, total);
    }

    private IQueryable<Reservation> OwnedReservations(Guid customerId) =>
        database.Reservations.AsNoTracking().Where(item => item.CustomerId == customerId);

    private IQueryable<PaymentAttempt> OwnedPayments(Guid customerId) => database.PaymentAttempts.AsNoTracking()
        .Where(item => OwnedReservations(customerId).Any(reservation => reservation.Id == item.ReservationId));

    private IQueryable<OrderDisplay> OwnedOrders(Guid customerId) =>
        from order in database.Orders.AsNoTracking()
        join reservation in OwnedReservations(customerId) on order.ReservationId equals reservation.Id
        join deal in database.Deals on reservation.DealId equals deal.Id
        select new OrderDisplay
        {
            Order = order, DealTitle = deal.Title, Quantity = reservation.Quantity, UnitPrice = reservation.UnitPrice
        };

    private sealed class OrderDisplay
    {
        internal required Order Order { get; init; }
        internal required string DealTitle { get; init; }
        internal int Quantity { get; init; }
        internal decimal UnitPrice { get; init; }

        internal OrderDto ToDto() =>
            new(Order.Id, Order.ReservationId, Order.PaymentAttemptId, Order.TotalAmount, Order.Currency, Order.CreatedAt)
            {
                DealTitle = DealTitle, Quantity = Quantity, UnitPrice = UnitPrice
            };
    }

    private async Task<LockedAttempt?> LockAttemptAsync(Guid id, bool skipLocked, CancellationToken cancellationToken)
    {
        var target = await (from attempt in database.PaymentAttempts
                            join reservation in database.Reservations on attempt.ReservationId equals reservation.Id
                            where attempt.Id == id
                            select new { reservation.DealId, reservation.Id }).SingleOrDefaultAsync(cancellationToken);
        if (target is null || await database.LockDealAsync(target.DealId, skipLocked, cancellationToken) is not { } deal ||
            await database.LockReservationAsync(deal.Id, target.Id, skipLocked, cancellationToken) is not { } lockedReservation)
        {
            return null;
        }
        var lockedAttempt = await (skipLocked
            ? database.PaymentAttempts.FromSql($"SELECT * FROM public.payment_attempts WHERE id = {id} FOR UPDATE SKIP LOCKED")
            : database.PaymentAttempts.FromSql($"SELECT * FROM public.payment_attempts WHERE id = {id} FOR UPDATE"))
            .SingleOrDefaultAsync(cancellationToken);
        return lockedAttempt is null ? null : new(deal, lockedReservation, lockedAttempt);
    }

    private static void CheckEligibility(Reservation reservation, DateTimeOffset now)
    {
        if (reservation.Status == ReservationStatus.PaymentPending)
        {
            throw ReservationException.Conflict("PAYMENT_ALREADY_PENDING", "The reservation already has a pending payment.");
        }
        if (reservation.Status == ReservationStatus.Expired ||
            (reservation.Status == ReservationStatus.Held && now >= reservation.ExpiresAt))
        {
            throw ReservationException.Conflict("HOLD_EXPIRED", "The reservation hold has expired.");
        }
        if (reservation.Status != ReservationStatus.Held)
        {
            throw ReservationException.Conflict("INVALID_STATE_TRANSITION", "Only held reservations can be paid.");
        }
    }

    private static PaymentReceipt? ReadReplay(IdempotencyRecord record) => record.ResponseBody is { } body
        ? JsonSerializer.Deserialize<PaymentReceipt>(body, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The stored payment response is incomplete.")
        : null;

    private static ProviderPayment ToProviderPayment(PaymentAttempt payment) =>
        new(payment.Id, payment.ProviderKey,
            new(payment.ReservationId, payment.Amount, payment.Currency, payment.MockScenario, payment.CardLastFour));

    private static PaymentDto ToPaymentDto(PaymentAttempt payment) =>
        new(payment.Id, payment.ReservationId, payment.Status.ToString(), payment.Amount, payment.Currency,
            payment.CardLastFour, payment.CreatedAt, payment.CompletedAt);

    private static ReservationException PaymentResourceMissing() => new(404, "RESOURCE_NOT_FOUND", "The resource does not exist.");
    private sealed record LockedAttempt(Deal Deal, Reservation Reservation, PaymentAttempt Attempt);
}
