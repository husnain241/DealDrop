using System.Text.Json.Serialization;

namespace DealDrop.Application.Deals;

[JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)]
public sealed record StockBalances(long TotalStock, long AvailableStock, long HeldStock, long SoldStock)
{
    internal StockBalances DifferenceFrom(StockBalances expected) =>
        new(TotalStock - expected.TotalStock, AvailableStock - expected.AvailableStock,
            HeldStock - expected.HeldStock, SoldStock - expected.SoldStock);
}

[JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)]
public sealed record ReservationStockTotals(long HeldStock, long SoldStock);

public sealed record InventoryReconciliationChecks(
    bool InventoryPresent,
    bool? TotalBalances,
    bool? QuantitiesNonNegative,
    bool LedgerInitialized,
    bool? LedgerMatchesInventory,
    bool? HeldMatchesReservations,
    bool? SoldMatchesReservations);

public sealed record InventoryReconciliationDto(
    Guid DealId, string DealTitle, StockBalances? Actual, StockBalances Expected, StockBalances? Differences,
    ReservationStockTotals ReservationTotals, InventoryReconciliationChecks Invariants, bool IsConsistent,
    IReadOnlyList<string> Discrepancies, DateTimeOffset ReconciledAt)
{
    [JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)]
    public long OutstandingOfferStock { get; init; }
}

public sealed record InventoryReconciliationSnapshot(
    Guid DealId, string DealTitle, StockBalances? Actual, StockBalances LedgerTotals, long InitialStockEntries,
    ReservationStockTotals ReservationTotals, DateTimeOffset ObservedAt)
{
    public long OutstandingOfferStock { get; init; }

    public InventoryReconciliationDto Evaluate()
    {
        var stock = Actual;
        var checks = new InventoryReconciliationChecks(
            stock is not null,
            stock is null ? null : stock.TotalStock == stock.AvailableStock + stock.HeldStock + stock.SoldStock,
            stock is null ? null : stock is { TotalStock: >= 0, AvailableStock: >= 0, HeldStock: >= 0, SoldStock: >= 0 },
            InitialStockEntries == 1,
            stock is null ? null : stock == LedgerTotals,
            stock is null ? null : stock.HeldStock == ReservationTotals.HeldStock + OutstandingOfferStock,
            stock is null ? null : stock.SoldStock == ReservationTotals.SoldStock);

        var discrepancies = new List<string>();
        if (!checks.InventoryPresent)
            discrepancies.Add("This deal has no inventory record.");
        if (checks.TotalBalances == false)
            discrepancies.Add("Actual total stock does not equal actual available, held and sold stock combined.");
        if (checks.QuantitiesNonNegative == false)
            discrepancies.Add("One or more actual stock quantities are negative.");
        if (!checks.LedgerInitialized)
            discrepancies.Add(InitialStockEntries == 0
                ? "The ledger is missing its initial stock movement."
                : "The ledger contains more than one initial stock movement.");
        if (checks.LedgerMatchesInventory == false)
            discrepancies.Add("One or more actual stock quantities differ from the sums of ledger movements.");
        if (checks.HeldMatchesReservations == false)
            discrepancies.Add("Actual held stock differs from the combined quantity in Held and Payment Pending reservations and outstanding offers.");
        if (checks.SoldMatchesReservations == false)
            discrepancies.Add("Actual sold stock differs from the quantity in Confirmed reservations.");

        return new InventoryReconciliationDto(DealId, DealTitle, stock, LedgerTotals,
            stock?.DifferenceFrom(LedgerTotals), ReservationTotals, checks, discrepancies.Count == 0,
            discrepancies, ObservedAt) { OutstandingOfferStock = OutstandingOfferStock };
    }
}
