using DealDrop.Application.Deals;

namespace DealDrop.UnitTests.Inventory;

public sealed class InventoryReconciliationTests
{
    [Fact]
    public void ZeroStockWithAnInitialLedgerMovementIsConsistent()
    {
        var zero = new StockBalances(0, 0, 0, 0);
        var snapshot = new InventoryReconciliationSnapshot(Guid.NewGuid(), "Deal", zero, zero, 1,
            new ReservationStockTotals(0, 0), DateTimeOffset.UnixEpoch);

        var result = snapshot.Evaluate();

        Assert.True(result.IsConsistent);
        Assert.Empty(result.Discrepancies);
        Assert.Equal(zero, result.Differences);
        Assert.Equal(snapshot.ObservedAt, result.ReconciledAt);
    }

    [Fact]
    public void ReportsEachFailedCheckAndPreservesSignedWideDifferences()
    {
        var snapshot = new InventoryReconciliationSnapshot(Guid.NewGuid(), "Deal",
            new StockBalances(5, -1, 2, 1), new StockBalances(4_000_000_000, 3, 1, 1), 2,
            new ReservationStockTotals(3, 2), DateTimeOffset.UnixEpoch);

        var result = snapshot.Evaluate();

        Assert.False(result.IsConsistent);
        Assert.Equal(new StockBalances(-3_999_999_995, -4, 1, 0), result.Differences);
        Assert.Equal(new InventoryReconciliationChecks(true, false, false, false, false, false, false), result.Invariants);
        Assert.Equal(6, result.Discrepancies.Count);
    }
}
