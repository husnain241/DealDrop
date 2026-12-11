using DealDrop.Application.Deals;
using DealDrop.Domain.Inventory;
using DealDrop.Domain.Reservations;
using DealDrop.Domain.Waitlist;
using Microsoft.EntityFrameworkCore;

namespace DealDrop.Infrastructure.Deals;

internal sealed partial class PostgresDealStore
{
    public async Task<InventoryReconciliationSnapshot> ReadReconciliationAsync(Guid id, DealActor actor,
        CancellationToken cancellationToken)
    {
        var ledgerTotals =
            from entry in database.StockLedgerEntries
            where entry.DealId == id
            group entry by entry.DealId into entries
            select new
            {
                DealId = entries.Key,
                Total = entries.Sum(entry => (long)entry.TotalDelta),
                Available = entries.Sum(entry => (long)entry.AvailableDelta),
                Held = entries.Sum(entry => (long)entry.HeldDelta),
                Sold = entries.Sum(entry => (long)entry.SoldDelta),
                InitialEntries = entries.LongCount(entry => entry.MovementType == StockMovementType.InitialStock)
            };

        var reservationTotals =
            from reservation in database.Reservations
            where reservation.DealId == id &&
                (reservation.Status == ReservationStatus.Held || reservation.Status == ReservationStatus.PaymentPending ||
                    reservation.Status == ReservationStatus.Confirmed)
            group reservation by reservation.DealId into reservations
            select new
            {
                DealId = reservations.Key,
                Held = reservations.Sum(reservation =>
                    reservation.Status == ReservationStatus.Confirmed ? 0L : reservation.Quantity),
                Sold = reservations.Sum(reservation =>
                    reservation.Status == ReservationStatus.Confirmed ? (long)reservation.Quantity : 0L)
            };

        // One statement gives the authorized deal and all balances the same PostgreSQL MVCC snapshot.
        var timestamps = database.Database.SqlQuery<DateTimeOffset>($"""SELECT statement_timestamp() AS "Value" """);
        var result = await (
            from deal in StaffDeals(actor)
            where deal.Id == id
            join inventory in database.DealInventories on deal.Id equals inventory.DealId into inventoryRows
            from inventory in inventoryRows.DefaultIfEmpty()
            join ledger in ledgerTotals on deal.Id equals ledger.DealId into ledgerRows
            from ledger in ledgerRows.DefaultIfEmpty()
            join reservations in reservationTotals on deal.Id equals reservations.DealId into reservationRows
            from reservations in reservationRows.DefaultIfEmpty()
            from observedAt in timestamps
            select new
            {
                deal.Id,
                deal.Title,
                Total = (int?)inventory.TotalStock,
                Available = (int?)inventory.AvailableStock,
                Held = (int?)inventory.HeldStock,
                Sold = (int?)inventory.SoldStock,
                ExpectedTotal = (long?)ledger.Total ?? 0L,
                ExpectedAvailable = (long?)ledger.Available ?? 0L,
                ExpectedHeld = (long?)ledger.Held ?? 0L,
                ExpectedSold = (long?)ledger.Sold ?? 0L,
                InitialEntries = (long?)ledger.InitialEntries ?? 0L,
                ReservationHeld = (long?)reservations.Held ?? 0L,
                ReservationSold = (long?)reservations.Sold ?? 0L,
                OutstandingOffers = database.WaitlistEntries.LongCount(entry => entry.DealId == deal.Id &&
                    entry.Status == WaitlistStatus.Offered),
                ObservedAt = observedAt
            }).SingleOrDefaultAsync(cancellationToken) ?? throw DealException.Missing();

        var actual = result.Total is { } total
            ? new StockBalances(total, result.Available!.Value, result.Held!.Value, result.Sold!.Value)
            : null;
        return new InventoryReconciliationSnapshot(result.Id, result.Title, actual,
            new StockBalances(result.ExpectedTotal, result.ExpectedAvailable, result.ExpectedHeld, result.ExpectedSold),
            result.InitialEntries, new ReservationStockTotals(result.ReservationHeld, result.ReservationSold),
            result.ObservedAt) { OutstandingOfferStock = result.OutstandingOffers };
    }
}
