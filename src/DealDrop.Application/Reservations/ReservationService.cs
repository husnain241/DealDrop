using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using DealDrop.Application.Accounts;
using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Reservations;

namespace DealDrop.Application.Reservations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReserveInput([property: JsonNumberHandling(JsonNumberHandling.Strict)] int Quantity);

public sealed record HoldReceipt(Guid Id, int Quantity, string Status, DateTimeOffset ExpiresAt,
    decimal UnitPrice, string Currency);

public sealed record ReservationDto(Guid Id, Guid DealId, Guid CustomerId, int Quantity, string Status,
    decimal UnitPrice, string Currency, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset UpdatedAt,
    DateTimeOffset? CancelledAt, DateTimeOffset? ExpiredAt, DateTimeOffset? ConfirmedAt)
{
    public string? DealTitle { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomerName { get; init; }

    public static ReservationDto From(Reservation value) =>
        new(value.Id, value.DealId, value.CustomerId, value.Quantity, value.Status.ToString(),
            value.UnitPrice, value.Currency, value.CreatedAt, value.ExpiresAt, value.UpdatedAt,
            value.CancelledAt, value.ExpiredAt, value.ConfirmedAt);
}

public sealed record ReservationHistoryDto(Guid Id, string? PreviousStatus, string NewStatus,
    Guid? ActorUserId, string ActorType, string Reason, DateTimeOffset CreatedAt);

public sealed record ReservationPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public readonly record struct ReservationPaging(int Page, int PageSize)
{
    public int Offset => (Page - 1) * PageSize;

    internal static ReservationPaging Validate(int page, int pageSize)
    {
        if (page < 1 || pageSize is < 1 or > 100 || (long)(page - 1) * pageSize > int.MaxValue)
        {
            throw ReservationException.Invalid("Provide a positive page number and a page size from 1 to 100.");
        }

        return new(page, pageSize);
    }
}

public sealed class ReservationException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;

    public static ReservationException Invalid(string message) => new(400, "VALIDATION_FAILED", message);
    public static ReservationException Missing() => new(404, "RESOURCE_NOT_FOUND", "The reservation or deal does not exist.");
    public static ReservationException Forbidden() => new(403, "FORBIDDEN", "Access forbidden.");
    public static ReservationException Unauthorized() => new(401, "UNAUTHENTICATED", "The session is no longer valid.");
    public static ReservationException Conflict(string code, string message) => new(409, code, message);
}

public interface IReservationStore
{
    Task<HoldReceipt> ReserveAsync(Guid dealId, int quantity, ActiveSession actor, string key, string fingerprint,
        CancellationToken cancellationToken);
    Task<ReservationDto> CancelAsync(Guid id, ActiveSession actor, CancellationToken cancellationToken);
    Task<ReservationDto> GetAsync(Guid id, AccountDto actor, CancellationToken cancellationToken);
    Task<ReservationPage<ReservationDto>> ListAsync(AccountDto actor, ReservationPaging paging, CancellationToken cancellationToken);
    Task<ReservationPage<ReservationHistoryDto>> HistoryAsync(Guid id, AccountDto actor, ReservationPaging paging,
        CancellationToken cancellationToken);
}

public interface IReservationExpiration
{
    Task<int> ExpireDueAsync(int batchSize, CancellationToken cancellationToken);
}

public sealed class ReservationService(IReservationStore store)
{
    public Task<HoldReceipt> ReserveAsync(Guid dealId, ReserveInput input, ActiveSession actor,
        string? key, CancellationToken cancellationToken)
    {
        if (input.Quantity <= 0)
        {
            throw ReservationException.Invalid("Quantity must be a positive integer.");
        }

        var material = string.Create(CultureInfo.InvariantCulture, $"reserve-v1:{dealId:D}:{input.Quantity}");
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
        return store.ReserveAsync(dealId, input.Quantity, actor, RequireIdempotencyKey(key), fingerprint, cancellationToken);
    }

    internal static string RequireIdempotencyKey(string? key) =>
        key is { Length: >= 1 and <= 128 } &&
        key.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or ':')
            ? key
            : throw ReservationException.Invalid("Supply one Idempotency-Key of 1 to 128 ASCII letters, digits, dots, hyphens, underscores or colons.");

    public Task<ReservationDto> CancelAsync(Guid id, ActiveSession actor, CancellationToken cancellationToken) =>
        store.CancelAsync(id, actor, cancellationToken);

    public Task<ReservationDto> GetAsync(Guid id, AccountDto actor, CancellationToken cancellationToken) =>
        store.GetAsync(id, actor, cancellationToken);

    public Task<ReservationPage<ReservationDto>> ListAsync(AccountDto actor, int page, int pageSize,
        CancellationToken cancellationToken) => store.ListAsync(actor, ReservationPaging.Validate(page, pageSize), cancellationToken);

    public Task<ReservationPage<ReservationHistoryDto>> HistoryAsync(Guid id, AccountDto actor, int page, int pageSize,
        CancellationToken cancellationToken) => store.HistoryAsync(id, actor, ReservationPaging.Validate(page, pageSize), cancellationToken);

    public static Reservation CreateHold(Guid id, Deal deal, DealInventory inventory, Guid customerId,
        int quantity, long allocated, DateTimeOffset now)
    {
        var status = RequireOpenDeal(deal, inventory, now);
        if (inventory.AvailableStock < quantity || status == DealStatus.SoldOut)
        {
            throw ReservationException.Conflict("INSUFFICIENT_STOCK", "There is not enough available stock.");
        }

        RequireCustomerCapacity(deal, allocated, quantity);
        return CreateReservation(id, deal, customerId, quantity, now);
    }

    public static Reservation CreateOfferHold(Guid id, Deal deal, DealInventory inventory, Guid customerId,
        long allocatedIncludingOffer, DateTimeOffset now)
    {
        RequireOpenDeal(deal, inventory, now);
        RequireCustomerCapacity(deal, allocatedIncludingOffer, 0);
        if (inventory.HeldStock < 1)
            throw new DomainRuleException("The offered unit is missing from held inventory.");

        return CreateReservation(id, deal, customerId, 1, now);
    }

    public static void RequireCustomerCapacity(Deal deal, long allocated, int additionalQuantity)
    {
        if (allocated > (long)deal.CustomerLimit - additionalQuantity)
        {
            throw ReservationException.Conflict("CUSTOMER_LIMIT_EXCEEDED", "The requested quantity exceeds the per-customer limit.");
        }
    }

    private static DealStatus RequireOpenDeal(Deal deal, DealInventory inventory, DateTimeOffset now)
    {
        if (deal.Status == DealStatus.Draft)
        {
            throw ReservationException.Missing();
        }

        var status = deal.StatusAt(inventory.AvailableStock, now);
        if (status is not (DealStatus.Live or DealStatus.SoldOut) || now < deal.GoLiveAt || now >= deal.EndAt)
        {
            throw ReservationException.Conflict("DEAL_NOT_LIVE", "The deal is not currently open for reservations.");
        }

        return status;
    }

    private static Reservation CreateReservation(Guid id, Deal deal, Guid customerId, int quantity, DateTimeOffset now)
    {
        try
        {
            return Reservation.Create(id, deal.Id, customerId, quantity, deal.DealPrice, deal.Currency,
                now, now.AddSeconds(deal.HoldDurationSeconds));
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw ReservationException.Invalid(exception.Message);
        }
    }

    public static void CancelHold(Reservation reservation, DateTimeOffset now)
    {
        if (reservation.Status == ReservationStatus.Expired ||
            (reservation.Status == ReservationStatus.Held && now >= reservation.ExpiresAt))
        {
            throw ReservationException.Conflict("HOLD_EXPIRED", "The reservation hold has expired.");
        }

        if (reservation.Status != ReservationStatus.Held)
        {
            throw ReservationException.Conflict("INVALID_STATE_TRANSITION", "Only held reservations can be cancelled.");
        }

        reservation.Cancel(now);
    }
}
