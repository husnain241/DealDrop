using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using DealDrop.Application.Accounts;
using DealDrop.Application.Reservations;
using DealDrop.Domain.Payments;

namespace DealDrop.Application.Payments;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PaymentInput(string? TestCardNumber);

public sealed record PaymentDto(Guid Id, Guid ReservationId, string Status, decimal Amount, string Currency,
    string? CardLastFour, DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt);

public sealed record OrderDto(Guid Id, Guid ReservationId, Guid PaymentAttemptId, decimal TotalAmount,
    string Currency, DateTimeOffset CreatedAt)
{
    public string? DealTitle { get; init; }
    public int? Quantity { get; init; }
    public decimal? UnitPrice { get; init; }
}

public sealed record PaymentReceipt(int StatusCode, PaymentDto Payment, string TraceId);

public sealed record ChargeRequest(Guid ReservationId, decimal Amount, string Currency, string Scenario, string? CardLastFour);
public sealed record ChargeResult(Guid Id, string Status);
public readonly record struct ChargeLookup(bool Missing, ChargeResult? Charge);
public sealed record ProviderPayment(Guid AttemptId, string Key, ChargeRequest Request);
public sealed record PaymentReconciliationLease(ProviderPayment Payment, int AttemptCount,
    TimeSpan PendingFor, TimeSpan PreviouslyPendingFor);
public sealed record PaymentClaim(Guid AttemptId, ProviderPayment? Submission, PaymentReceipt? Replay);

public sealed class PaymentOptions
{
    public string BaseUrl { get; set; } = "http://127.0.0.1:5081";
    public int TimeoutSeconds { get; set; } = 3;
    public int PollSeconds { get; set; } = 2;
    public int BatchSize { get; set; } = 20;
    public int MaxBackoffSeconds { get; set; } = 60;

    public bool IsValid() => Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) &&
        uri.Scheme is "http" or "https" && string.IsNullOrEmpty(uri.UserInfo) &&
        string.IsNullOrEmpty(uri.Query) && string.IsNullOrEmpty(uri.Fragment) &&
        TimeoutSeconds is >= 1 and <= 10 && PollSeconds is >= 1 and <= 60 &&
        BatchSize is >= 1 and <= 100 && MaxBackoffSeconds >= PollSeconds && MaxBackoffSeconds <= 3600;
}

public interface IPaymentProvider
{
    Task<ChargeResult?> SubmitAsync(ProviderPayment payment, CancellationToken cancellationToken);
    Task<ChargeLookup> LookupAsync(string key, CancellationToken cancellationToken);
}

public interface IPaymentStore
{
    Task<PaymentClaim> ClaimAsync(Guid id, ActiveSession actor, string key, string fingerprint,
        string scenario, string lastFour, CancellationToken cancellationToken);
    Task<PaymentReceipt> PublishAsync(ActiveSession actor, string key, bool uncertain, string traceId, CancellationToken cancellationToken);
    Task<bool> FinalizeAsync(Guid attemptId, ChargeResult charge, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> FindDueAsync(CancellationToken cancellationToken);
    Task<PaymentReconciliationLease?> LeaseAsync(Guid attemptId, CancellationToken cancellationToken);
    Task<PaymentDto> GetPaymentAsync(Guid id, Guid customerId, CancellationToken cancellationToken);
    Task<ReservationPage<PaymentDto>> ListPaymentsAsync(Guid reservationId, Guid customerId,
        ReservationPaging paging, CancellationToken cancellationToken);
    Task<OrderDto> GetOrderAsync(Guid id, Guid customerId, CancellationToken cancellationToken);
    Task<ReservationPage<OrderDto>> ListOrdersAsync(Guid customerId, ReservationPaging paging, CancellationToken cancellationToken);
}

public sealed class PaymentService(IPaymentStore store, IPaymentProvider provider)
{
    public async Task<PaymentReceipt> PayAsync(Guid id, PaymentInput input, ActiveSession actor,
        string? key, string traceId, CancellationToken cancellationToken)
    {
        var validKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            ReservationService.RequireIdempotencyKey(key))));
        var (scenario, lastFour) = input.TestCardNumber switch
        {
            "4242424242424242" => ("Approved", "4242"),
            "4000000000000002" => ("Declined", "0002"),
            "4000000000000119" => ("Timeout", "0119"),
            _ => throw new ReservationException(400, "INVALID_TEST_CARD", "Use a supported mock test card.")
        };
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"pay-v1:{id:D}:{scenario}:{lastFour}")));
        var claim = await store.ClaimAsync(id, actor, validKey, fingerprint, scenario, lastFour, cancellationToken);
        if (claim.Replay is { } replay)
        {
            return replay;
        }

        var uncertain = false;
        if (claim.Submission is { } submission)
        {
            var charge = await provider.SubmitAsync(submission, cancellationToken);
            uncertain = !IsDefinitive(charge);
            if (!uncertain)
            {
                await store.FinalizeAsync(claim.AttemptId, charge!, cancellationToken);
            }
        }

        return await store.PublishAsync(actor, validKey, uncertain, traceId, cancellationToken);
    }

    public Task<PaymentDto> GetPaymentAsync(Guid id, AccountDto actor, CancellationToken cancellationToken) =>
        store.GetPaymentAsync(id, RequireCustomer(actor), cancellationToken);

    public Task<ReservationPage<PaymentDto>> ListPaymentsAsync(Guid id, AccountDto actor, int page, int pageSize,
        CancellationToken cancellationToken) =>
        store.ListPaymentsAsync(id, RequireCustomer(actor), ReservationPaging.Validate(page, pageSize), cancellationToken);

    public Task<OrderDto> GetOrderAsync(Guid id, AccountDto actor, CancellationToken cancellationToken) =>
        store.GetOrderAsync(id, RequireCustomer(actor), cancellationToken);

    public Task<ReservationPage<OrderDto>> ListOrdersAsync(AccountDto actor, int page, int pageSize,
        CancellationToken cancellationToken) =>
        store.ListOrdersAsync(RequireCustomer(actor), ReservationPaging.Validate(page, pageSize), cancellationToken);

    internal static bool IsDefinitive(ChargeResult? result) =>
        result is { Status: nameof(PaymentStatus.Approved) or nameof(PaymentStatus.Declined) } && result.Id != Guid.Empty;

    private static Guid RequireCustomer(AccountDto actor) => actor.Role == BusinessRoles.Customer
        ? actor.Id : throw ReservationException.Forbidden();
}
