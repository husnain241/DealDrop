namespace DealDrop.Domain.Inventory;

public readonly record struct InventoryDelta(
    int TotalDelta,
    int AvailableDelta,
    int HeldDelta,
    int SoldDelta);
