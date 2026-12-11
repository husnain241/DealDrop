namespace DealDrop.Domain.Inventory;

public enum StockMovementType
{
    InitialStock,
    Reserve,
    Cancel,
    Expire,
    Confirm,
    Adjustment,
    WaitlistOffer,
    WaitlistRelease,
    WaitlistClaim
}
