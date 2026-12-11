using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using DealDrop.Application.Accounts;
using DealDrop.Application.Deals;
using DealDrop.Application.Reservations;

namespace DealDrop.Application.Waitlist;

public sealed record WaitlistEntryDto(Guid Id, Guid DealId, string DealTitle, string ImageUrl, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset? OfferedAt, DateTimeOffset? OfferExpiresAt, DateTimeOffset? ClaimedAt,
    Guid? ReservationId, DateTimeOffset UpdatedAt, int? QueuePosition, string? Reason)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? CustomerId { get; init; }
}

public sealed record WaitlistJoinResult(WaitlistEntryDto Entry, bool Created);
public sealed record ActiveWaitlistOffers(int Count);

public sealed class WaitlistOptions
{
    public int OfferDurationSeconds { get; set; } = 300;
    public int PollSeconds { get; set; } = 5;
    public int BatchSize { get; set; } = 100;
}

public interface IWaitlistStore
{
    Task<WaitlistJoinResult> JoinAsync(Guid dealId, ActiveSession actor, string key, string fingerprint, CancellationToken cancellationToken);
    Task<WaitlistEntryDto> CurrentAsync(Guid dealId, Guid customerId, CancellationToken cancellationToken);
    Task<ReservationPage<WaitlistEntryDto>> ListAsync(Guid customerId, ReservationPaging paging, bool activeOnly,
        CancellationToken cancellationToken);
    Task<ActiveWaitlistOffers> ActiveOffersAsync(Guid customerId, CancellationToken cancellationToken);
    Task<ReservationDto> ClaimAsync(Guid id, ActiveSession actor, CancellationToken cancellationToken);
    Task<WaitlistEntryDto> LeaveAsync(Guid id, ActiveSession actor, CancellationToken cancellationToken);
    Task<ReservationPage<WaitlistEntryDto>> StaffListAsync(Guid dealId, DealActor actor, ReservationPaging paging,
        CancellationToken cancellationToken);
}

public interface IWaitlistProcessor
{
    Task<int> ProcessDueAsync(int batchSize, CancellationToken cancellationToken);
}

public sealed class WaitlistService(IWaitlistStore store)
{
    public Task<WaitlistJoinResult> JoinAsync(Guid dealId, ActiveSession actor, string? key, CancellationToken cancellationToken)
    {
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"waitlist-join-v1:{dealId:D}")));
        return store.JoinAsync(dealId, actor, ReservationService.RequireIdempotencyKey(key), fingerprint, cancellationToken);
    }

    public Task<WaitlistEntryDto> CurrentAsync(Guid dealId, ActiveSession actor, CancellationToken cancellationToken) =>
        store.CurrentAsync(dealId, actor.User.Id, cancellationToken);

    public Task<ReservationPage<WaitlistEntryDto>> ListAsync(ActiveSession actor, int page, int pageSize, bool activeOnly,
        CancellationToken cancellationToken) =>
        store.ListAsync(actor.User.Id, ReservationPaging.Validate(page, pageSize), activeOnly, cancellationToken);

    public Task<ActiveWaitlistOffers> ActiveOffersAsync(ActiveSession actor, CancellationToken cancellationToken) =>
        store.ActiveOffersAsync(actor.User.Id, cancellationToken);

    public Task<ReservationDto> ClaimAsync(Guid id, ActiveSession actor, CancellationToken cancellationToken) =>
        store.ClaimAsync(id, actor, cancellationToken);

    public Task<WaitlistEntryDto> LeaveAsync(Guid id, ActiveSession actor, CancellationToken cancellationToken) =>
        store.LeaveAsync(id, actor, cancellationToken);

    public Task<ReservationPage<WaitlistEntryDto>> StaffListAsync(Guid dealId, DealActor actor, int page, int pageSize,
        CancellationToken cancellationToken) =>
        store.StaffListAsync(dealId, actor, ReservationPaging.Validate(page, pageSize), cancellationToken);
}
