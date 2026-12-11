using DealDrop.Domain.Common;
using DealDrop.Domain.Deals;
using DealDrop.Domain.Inventory;

namespace DealDrop.Application.Deals;

public sealed class DealService(IDealStore store)
{
    public async Task<DealPage<DealDto>> ListPublicAsync(int page, int pageSize, CancellationToken cancellationToken,
        bool includeSoldOut = false) =>
        (await store.ListAsync(DealPaging.Validate(page, pageSize) with { IncludeSoldOut = includeSoldOut }, null, cancellationToken))
        .Map(deal => deal.ToPublic());

    public async Task<DealDto> GetPublicAsync(Guid id, CancellationToken cancellationToken) =>
        (await store.GetAsync(id, null, cancellationToken)).ToPublic();

    public async Task<DealPage<StaffDealDto>> ListStaffAsync(DealActor actor, int page, int pageSize,
        CancellationToken cancellationToken) =>
        (await store.ListAsync(DealPaging.Validate(page, pageSize), actor, cancellationToken)).Map(deal => deal.ToStaff());

    public async Task<StaffDealDto> GetStaffAsync(Guid id, DealActor actor, CancellationToken cancellationToken) =>
        (await store.GetAsync(id, actor, cancellationToken)).ToStaff();

    public async Task<InventoryDto> GetInventoryAsync(Guid id, DealActor actor, CancellationToken cancellationToken) =>
        (await store.GetAsync(id, actor, cancellationToken)).ToInventory();

    public Task<LedgerPageDto> GetLedgerAsync(Guid id, DealActor actor, int page, int pageSize,
        CancellationToken cancellationToken) =>
        store.LedgerAsync(id, actor, DealPaging.Validate(page, pageSize), cancellationToken);

    public async Task<InventoryReconciliationDto> ReconcileInventoryAsync(Guid id, DealActor actor,
        CancellationToken cancellationToken) =>
        (await store.ReadReconciliationAsync(id, actor, cancellationToken)).Evaluate();

    public async Task<StaffDealDto> CreateAsync(CreateDealInput input, DealActor actor, CancellationToken cancellationToken)
    {
        var details = ValidateDetails(input);
        if (input.TotalStock < 0)
        {
            throw DealException.Invalid("Total stock must be nonnegative.");
        }

        var id = Guid.NewGuid();
        var result = await store.CreateAsync(actor, now =>
        {
            var deal = CreateDeal(id, actor.UserId, details, now);
            var (inventory, delta) = DealInventory.Initialize(id, input.TotalStock, now);
            return (deal, inventory, StockLedgerEntry.Create(Guid.NewGuid(), id, null, actor.UserId, ActorType.User,
                StockMovementType.InitialStock, delta, "Initial stock", now));
        }, cancellationToken);
        return result.ToStaff();
    }

    public async Task<StaffDealDto> EditAsync(Guid id, DealInput input, DealActor actor, CancellationToken cancellationToken)
    {
        var details = ValidateDetails(input);
        var result = await store.ChangeAsync(id, actor, adminOnly: false, snapshot =>
        {
            ValidateCommand(() => snapshot.Deal.UpdateDraft(details.Title, details.Description, details.ImageUrl,
                details.OriginalPrice, details.DealPrice, details.Currency, details.GoLiveAt, details.EndAt,
                details.CustomerLimit, details.HoldDurationSeconds, snapshot.ObservedAt));
            return null;
        }, cancellationToken);
        return result.ToStaff();
    }

    public async Task<StaffDealDto> ScheduleAsync(Guid id, DealActor actor, CancellationToken cancellationToken)
    {
        var result = await store.ChangeAsync(id, actor, adminOnly: false, snapshot =>
        {
            ValidateCommand(() => snapshot.Deal.Schedule(snapshot.ObservedAt));
            return null;
        }, cancellationToken);
        return result.ToStaff();
    }

    public async Task<StaffDealDto> AdjustAsync(Guid id, StockAdjustmentInput input, DealActor actor,
        CancellationToken cancellationToken)
    {
        if (input.QuantityDelta is 0 or int.MinValue)
        {
            throw DealException.Invalid("Specify a nonzero adjustment between -2147483647 and 2147483647.");
        }

        var reason = input.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 500 || reason.Contains('\0'))
        {
            throw DealException.Invalid("Provide an adjustment reason of up to 500 characters.");
        }

        var entryId = Guid.NewGuid();
        var result = await store.ChangeAsync(id, actor, adminOnly: true, snapshot =>
        {
            var (deal, inventory, now) = snapshot;
            if (snapshot.EffectiveStatus == DealStatus.Ended)
            {
                throw DealException.Conflict("Stock cannot be adjusted after the deal ends.");
            }

            if ((long)inventory.AvailableStock + input.QuantityDelta < 0)
            {
                throw new DealException(409, "INSUFFICIENT_STOCK", "The adjustment would remove more stock than is available.");
            }

            if ((long)inventory.TotalStock + input.QuantityDelta > int.MaxValue)
            {
                throw new DealException(409, "STOCK_LIMIT_EXCEEDED", "The adjustment exceeds the supported stock balance.");
            }

            var delta = inventory.AdjustAvailableStock(input.QuantityDelta, now);
            deal.RefreshStatus(inventory.AvailableStock, now);
            return StockLedgerEntry.Create(entryId, id, null, actor.UserId, ActorType.User,
                StockMovementType.Adjustment, delta, reason, now);
        }, cancellationToken);
        return result.ToStaff();
    }

    private static Deal CreateDeal(Guid id, Guid creatorId, DealInput details, DateTimeOffset now)
    {
        try
        {
            return Deal.Create(id, creatorId, details.Title, details.Description, details.ImageUrl, details.OriginalPrice,
                details.DealPrice, details.Currency, details.GoLiveAt, details.EndAt, details.CustomerLimit,
                details.HoldDurationSeconds, now);
        }
        catch (ArgumentException exception)
        {
            throw DealException.Invalid(exception.Message);
        }
    }

    private static void ValidateCommand(Action command)
    {
        try
        {
            command();
        }
        catch (ArgumentException exception)
        {
            throw DealException.Invalid(exception.Message);
        }
        catch (DomainRuleException exception)
        {
            throw DealException.Conflict(exception.Message);
        }
    }

    private static DealInput ValidateDetails(DealInput input)
    {
        var title = input.Title?.Trim();
        var description = input.Description?.Trim();
        var imageUrl = input.ImageUrl?.Trim();
        if (string.IsNullOrEmpty(title) || title.Any(char.IsControl) ||
            string.IsNullOrEmpty(description) || description.Length > 4000 || description.Contains('\0'))
        {
            throw DealException.Invalid("Provide a title and a description of up to 4000 characters.");
        }

        if (string.IsNullOrEmpty(imageUrl) || imageUrl.Length > 2048 ||
            imageUrl.Any(character => char.IsControl(character) || char.IsWhiteSpace(character) || character == '\\') ||
            !Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw DealException.Invalid("Provide an absolute HTTP or HTTPS image URL without credentials.");
        }

        if (input.GoLiveAt == default || input.EndAt == default)
        {
            throw DealException.Invalid("Provide the go-live and end timestamps.");
        }

        return input with
        {
            Title = title,
            Description = description,
            ImageUrl = imageUrl,
            GoLiveAt = ToDatabaseTime(input.GoLiveAt),
            EndAt = ToDatabaseTime(input.EndAt)
        };
    }

    private static DateTimeOffset ToDatabaseTime(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return utc.AddTicks(-utc.Ticks % 10);
    }
}
