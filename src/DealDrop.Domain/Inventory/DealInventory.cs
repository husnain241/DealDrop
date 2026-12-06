using DealDrop.Domain.Common;

namespace DealDrop.Domain.Inventory;

public sealed class DealInventory
{
    private DealInventory(Guid dealId, int totalStock, int availableStock, int heldStock, int soldStock, DateTimeOffset updatedAt)
    {
        DealId = dealId;
        TotalStock = totalStock;
        AvailableStock = availableStock;
        HeldStock = heldStock;
        SoldStock = soldStock;
        UpdatedAt = updatedAt;
    }

    public Guid DealId { get; }
    public int TotalStock { get; private set; }
    public int AvailableStock { get; private set; }
    public int HeldStock { get; private set; }
    public int SoldStock { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static (DealInventory Inventory, InventoryDelta Delta) Initialize(
        Guid dealId, int initialStock, DateTimeOffset now)
    {
        DomainValidation.Id(dealId, nameof(dealId));
        ArgumentOutOfRangeException.ThrowIfNegative(initialStock);

        return (
            new DealInventory(dealId, initialStock, initialStock, 0, 0, DomainValidation.Utc(now)),
            new InventoryDelta(initialStock, initialStock, 0, 0));
    }

    public InventoryDelta Reserve(int quantity, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        return Apply(new InventoryDelta(0, -quantity, quantity, 0), now);
    }

    public InventoryDelta Release(int quantity, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        return Apply(new InventoryDelta(0, quantity, -quantity, 0), now);
    }

    public InventoryDelta Confirm(int quantity, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        return Apply(new InventoryDelta(0, 0, -quantity, quantity), now);
    }

    public InventoryDelta AdjustAvailableStock(int quantityDelta, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfZero(quantityDelta);
        return Apply(new InventoryDelta(quantityDelta, quantityDelta, 0, 0), now);
    }

    private InventoryDelta Apply(InventoryDelta delta, DateTimeOffset now)
    {
        var updatedAt = DomainValidation.EventTime(now, UpdatedAt, nameof(now));
        var total = (long)TotalStock + delta.TotalDelta;
        var available = (long)AvailableStock + delta.AvailableDelta;
        var held = (long)HeldStock + delta.HeldDelta;
        var sold = (long)SoldStock + delta.SoldDelta;

        if (available < 0)
        {
            throw new DomainRuleException("There is not enough available stock for this movement.");
        }

        if (held < 0)
        {
            throw new DomainRuleException("There is not enough held stock for this movement.");
        }

        // Balanced deltas keep the total equal to the sum of the balances.
        // With each balance non-negative, a valid total bounds all three balances.
        if (total > int.MaxValue)
        {
            throw new DomainRuleException("This movement would exceed the supported total stock.");
        }

        TotalStock = (int)total;
        AvailableStock = (int)available;
        HeldStock = (int)held;
        SoldStock = (int)sold;
        UpdatedAt = updatedAt;
        return delta;
    }
}
