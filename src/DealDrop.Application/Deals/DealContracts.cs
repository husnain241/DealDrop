using System.Text.Json.Serialization;
using DealDrop.Application.Accounts;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;

namespace DealDrop.Application.Deals;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public record DealInput(
    string Title, string Description, string ImageUrl, decimal OriginalPrice, decimal DealPrice,
    string Currency, DateTimeOffset GoLiveAt, DateTimeOffset EndAt, int CustomerLimit, int HoldDurationSeconds);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateDealInput(
    string Title, string Description, string ImageUrl, decimal OriginalPrice, decimal DealPrice,
    string Currency, DateTimeOffset GoLiveAt, DateTimeOffset EndAt, int CustomerLimit, int HoldDurationSeconds,
    [property: JsonRequired] int TotalStock)
    : DealInput(Title, Description, ImageUrl, OriginalPrice, DealPrice, Currency, GoLiveAt, EndAt, CustomerLimit,
        HoldDurationSeconds);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StockAdjustmentInput(int QuantityDelta, string Reason);

public record DealDto(
    Guid Id, string Title, string Description, string ImageUrl, decimal OriginalPrice, decimal DealPrice,
    string Currency, DateTimeOffset GoLiveAt, DateTimeOffset EndAt, int CustomerLimit, int HoldDurationSeconds,
    string Status, int AvailableStock);

public sealed record StaffDealDto(
    DealDto Deal, Guid CreatedByUserId, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, InventoryDto Inventory);

public sealed record InventoryDto(
    Guid DealId, int TotalStock, int AvailableStock, int HeldStock, int SoldStock, DateTimeOffset UpdatedAt);

public sealed record LedgerEntryDto(
    Guid Id, Guid DealId, Guid? ReservationId, Guid? ActorUserId, string ActorType, string MovementType,
    int TotalDelta, int AvailableDelta, int HeldDelta, int SoldDelta, string Reason, DateTimeOffset CreatedAt)
{
    public string? ActorName { get; init; }
    public string? ActorRole { get; init; }
    public Guid? WaitlistEntryId { get; init; }
}

public sealed record LedgerPageDto(IReadOnlyList<LedgerEntryDto> Items, int Page, int PageSize, int TotalCount,
    string DealTitle, InventoryDto Inventory);

public sealed record DealPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    internal DealPage<TResult> Map<TResult>(Func<T, TResult> project) =>
        new(Items.Select(project).ToArray(), Page, PageSize, TotalCount);
}

public readonly record struct DealPaging(int Page, int PageSize)
{
    public int Offset => (Page - 1) * PageSize;
    public bool IncludeSoldOut { get; init; }

    internal static DealPaging Validate(int page, int pageSize)
    {
        if (page < 1 || pageSize is < 1 or > 100 || (long)(page - 1) * pageSize > int.MaxValue)
        {
            throw DealException.Invalid("Provide a positive page number and a page size from 1 to 100.");
        }

        return new DealPaging(page, pageSize);
    }
}

public readonly record struct DealActor(Guid UserId, Guid SessionId, string Role)
{
    public static bool CanManage(Guid userId, string? role, Guid ownerId) =>
        ownerId != Guid.Empty &&
        (role == BusinessRoles.Admin || (role == BusinessRoles.DealManager && userId == ownerId));
}

public sealed class DealException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;

    public static DealException Invalid(string message) => new(400, "VALIDATION_FAILED", message);
    public static DealException Missing() => new(404, "RESOURCE_NOT_FOUND", "The deal does not exist.");
    public static DealException Conflict(string message) => new(409, "INVALID_STATE_TRANSITION", message);
}

public sealed record DealSnapshot(Deal Deal, DealInventory Inventory, DateTimeOffset ObservedAt)
{
    public DealStatus EffectiveStatus => Deal.StatusAt(Inventory.AvailableStock, ObservedAt);

    internal DealDto ToPublic() => new(Deal.Id, Deal.Title, Deal.Description, Deal.ImageUrl, Deal.OriginalPrice,
        Deal.DealPrice, Deal.Currency, Deal.GoLiveAt, Deal.EndAt, Deal.CustomerLimit, Deal.HoldDurationSeconds,
        EffectiveStatus.ToString(), Inventory.AvailableStock);

    internal InventoryDto ToInventory() => new(Deal.Id, Inventory.TotalStock, Inventory.AvailableStock,
        Inventory.HeldStock, Inventory.SoldStock, Inventory.UpdatedAt);

    internal StaffDealDto ToStaff() =>
        new(ToPublic(), Deal.CreatedByUserId, Deal.CreatedAt, Deal.UpdatedAt, ToInventory());
}

public interface IDealStore
{
    Task<DealPage<DealSnapshot>> ListAsync(DealPaging paging, DealActor? actor, CancellationToken cancellationToken);
    Task<DealSnapshot> GetAsync(Guid id, DealActor? actor, CancellationToken cancellationToken);
    Task<LedgerPageDto> LedgerAsync(Guid id, DealActor actor, DealPaging paging, CancellationToken cancellationToken);
    Task<InventoryReconciliationSnapshot> ReadReconciliationAsync(Guid id, DealActor actor,
        CancellationToken cancellationToken);

    Task<DealSnapshot> CreateAsync(DealActor actor,
        Func<DateTimeOffset, (Deal Deal, DealInventory Inventory, StockLedgerEntry Entry)> create,
        CancellationToken cancellationToken);

    Task<DealSnapshot> ChangeAsync(Guid id, DealActor actor, bool adminOnly,
        Func<DealSnapshot, StockLedgerEntry?> change, CancellationToken cancellationToken);
}

public interface IDealLifecycleProcessor
{
    Task<int> ProcessDueAsync(int batchSize, CancellationToken cancellationToken);
}
