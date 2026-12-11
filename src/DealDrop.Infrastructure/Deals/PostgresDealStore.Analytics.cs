using System.Text.Json;
using DealDrop.Application.Analytics;
using DealDrop.Application.Deals;
using Microsoft.EntityFrameworkCore;

namespace DealDrop.Infrastructure.Deals;

internal sealed partial class PostgresDealStore
{
    public async Task<AnalyticsReport> ReadAsync(AnalyticsFilter filter, DealActor actor,
        CancellationToken cancellationToken)
    {
        var owner = StaffOwnerFilter(actor);
        // Independent event aggregates share one MVCC snapshot and one authorized set of deals.
        var payload = await database.Database.SqlQuery<string>($"""
            WITH inputs AS (
                SELECT statement_timestamp() AS observed_at, {filter.From}::timestamptz AS requested_from,
                    {filter.To}::timestamptz AS requested_to, {owner}::uuid AS owner_id,
                    {filter.DealId}::uuid AS deal_id, {filter.Status}::text AS deal_status,
                    {filter.Granularity}::text AS granularity, {filter.TrendCurrency}::text AS requested_currency
            ),
            bounds AS (
                SELECT inputs.*,
                    coalesce(requested_from, utc_today - interval '696 hours') AS starts_at,
                    coalesce(requested_to, utc_today + interval '24 hours') AS ends_at,
                    CASE granularity WHEN 'week' THEN interval '168 hours' ELSE interval '24 hours' END AS step,
                    '1970-01-05T00:00:00Z'::timestamptz AS origin
                FROM inputs
                CROSS JOIN LATERAL (SELECT date_bin('24 hours', observed_at, '1970-01-01T00:00:00Z'::timestamptz)
                    AS utc_today) day_boundary
            ),
            visible_deals AS MATERIALIZED (
                SELECT d.id, d.title, d.go_live_at, d.end_at, i.total_stock, i.available_stock, i.held_stock, i.sold_stock,
                    CASE
                        WHEN d.status IN ('Draft', 'Ended') THEN d.status
                        WHEN b.observed_at >= d.end_at THEN 'Ended'
                        WHEN d.status = 'Scheduled' AND b.observed_at < d.go_live_at THEN 'Scheduled'
                        WHEN i.deal_id IS NULL THEN d.status
                        WHEN i.available_stock = 0 THEN 'SoldOut'
                        ELSE 'Live'
                    END AS status
                FROM public.deals d
                CROSS JOIN bounds b
                LEFT JOIN public.deal_inventory i ON i.deal_id = d.id
                WHERE (b.owner_id IS NULL OR d.created_by_user_id = b.owner_id)
                  AND (b.deal_id IS NULL OR d.id = b.deal_id)
            ),
            scoped_deals AS MATERIALIZED (
                SELECT d.* FROM visible_deals d CROSS JOIN bounds b
                WHERE b.deal_status IS NULL OR d.status = b.deal_status
            ),
            selected_deal AS (
                SELECT d.* FROM visible_deals d JOIN bounds b ON b.deal_id = d.id
            ),
            deal_counts AS (
                SELECT status, count(*) AS count FROM scoped_deals GROUP BY status
            ),
            inventory AS (
                SELECT sum(total_stock) AS total, sum(available_stock) AS available,
                    sum(held_stock) AS held, sum(sold_stock) AS sold
                FROM scoped_deals HAVING count(*) > 0 AND count(total_stock) = count(*)
            ),
            reservation_period AS (
                SELECT r.status, date_bin(b.step, r.created_at, b.origin) AS bucket
                FROM scoped_deals d JOIN public.reservations r ON r.deal_id = d.id CROSS JOIN bounds b
                WHERE r.created_at >= b.starts_at AND r.created_at < b.ends_at
            ),
            reservation_counts AS (
                SELECT status, count(*) AS count FROM reservation_period GROUP BY status
            ),
            reservation_trend AS (
                SELECT bucket, count(*) AS count FROM reservation_period GROUP BY bucket
            ),
            waitlist_entries_period AS (
                SELECT count(*) AS total_entries
                FROM scoped_deals d JOIN public.waitlist_entries w ON w.deal_id = d.id CROSS JOIN bounds b
                WHERE w.created_at >= b.starts_at AND w.created_at < b.ends_at
            ),
            waitlist_offers_period AS (
                SELECT count(*) AS issued,
                    count(*) FILTER (WHERE w.status = 'Claimed') AS claimed,
                    count(*) FILTER (WHERE w.status = 'Expired') AS expired
                FROM scoped_deals d JOIN public.waitlist_entries w ON w.deal_id = d.id CROSS JOIN bounds b
                WHERE w.offered_at >= b.starts_at AND w.offered_at < b.ends_at
            ),
            payments AS (
                SELECT count(*) FILTER (WHERE p.status = 'Approved') AS approved,
                    count(*) FILTER (WHERE p.status = 'Declined') AS declined,
                    count(*) FILTER (WHERE p.status = 'Pending') AS pending
                FROM scoped_deals d
                JOIN public.reservations r ON r.deal_id = d.id
                JOIN public.payment_attempts p ON p.reservation_id = r.id
                CROSS JOIN bounds b
                WHERE p.status = 'Pending' OR (p.completed_at >= b.starts_at AND p.completed_at < b.ends_at)
            ),
            order_period AS (
                SELECT d.id AS deal_id, o.currency, o.total_amount AS amount,
                    date_bin(b.step, o.created_at, b.origin) AS bucket
                FROM scoped_deals d
                JOIN public.reservations r ON r.deal_id = d.id
                JOIN public.orders o ON o.reservation_id = r.id
                CROSS JOIN bounds b
                WHERE o.created_at >= b.starts_at AND o.created_at < b.ends_at
            ),
            revenue AS (
                SELECT currency, count(*) AS orders, sum(amount) AS amount FROM order_period GROUP BY currency
            ),
            trend_currency AS (
                SELECT coalesce(requested_currency,
                    (SELECT currency FROM revenue ORDER BY orders DESC, currency LIMIT 1)) AS currency
                FROM bounds
            ),
            revenue_trend AS (
                SELECT bucket, sum(amount) AS amount
                FROM order_period o JOIN trend_currency t ON o.currency = t.currency GROUP BY bucket
            ),
            rankings AS (
                SELECT deal_id, count(*) AS orders FROM order_period
                GROUP BY deal_id ORDER BY orders DESC, deal_id LIMIT 10
            ),
            ranking_revenue AS (
                SELECT o.deal_id, o.currency, count(*) AS orders, sum(o.amount) AS amount
                FROM order_period o JOIN rankings r ON r.deal_id = o.deal_id GROUP BY o.deal_id, o.currency
            ),
            buckets AS (
                SELECT series.bucket
                FROM bounds b
                CROSS JOIN LATERAL generate_series(date_bin(b.step, b.starts_at, b.origin), b.ends_at, b.step)
                    AS series(bucket)
                WHERE series.bucket < b.ends_at
            ),
            ledger_steps AS (
                SELECT l.created_at, sum(l.total_delta) AS total_delta, sum(l.held_delta) AS held_delta,
                    sum(l.sold_delta) AS sold_delta, sum(l.available_delta) AS available_delta,
                    count(*) FILTER (WHERE l.movement_type = 'InitialStock') AS initial_movements,
                    count(*) FILTER (WHERE l.waitlist_entry_id IS NULL) AS ordinary_movements
                FROM selected_deal d JOIN public.stock_ledger l ON l.deal_id = d.id
                WHERE d.status IN ('Live', 'SoldOut', 'Ended')
                GROUP BY l.created_at
            ),
            ledger_history AS (
                SELECT l.*, sum(l.available_delta) OVER (ORDER BY l.created_at) AS available_after
                FROM ledger_steps l
            ),
            first_sell_out AS (
                SELECT min(l.created_at) FILTER (
                    WHERE l.available_after = 0 AND l.available_delta < 0
                      AND l.created_at >= d.go_live_at AND l.created_at < d.end_at
                ) AS occurred_at
                FROM selected_deal d CROSS JOIN bounds b CROSS JOIN ledger_history l
                GROUP BY d.go_live_at, d.end_at, d.total_stock, d.available_stock, d.held_stock, d.sold_stock, b.observed_at
                HAVING sum(l.initial_movements) = 1
                    AND min(l.created_at) FILTER (WHERE l.initial_movements = 1) = min(l.created_at)
                    AND min(l.created_at) <= d.go_live_at AND max(l.created_at) <= b.observed_at
                    AND max(l.ordinary_movements) <= 1 AND min(l.available_after) >= 0
                    AND sum(l.total_delta) = d.total_stock AND sum(l.available_delta) = d.available_stock
                    AND sum(l.held_delta) = d.held_stock AND sum(l.sold_delta) = d.sold_stock
            )
            SELECT jsonb_build_object(
                'observedAt', b.observed_at,
                'period', jsonb_build_object('from', b.starts_at, 'to', b.ends_at, 'granularity', b.granularity),
                'deal', (SELECT jsonb_build_object('id', id, 'title', title, 'status', status,
                    'goLiveAt', go_live_at, 'firstSoldOutAt', (SELECT occurred_at FROM first_sell_out)) FROM selected_deal),
                'dealStatuses', coalesce((SELECT jsonb_agg(to_jsonb(d) ORDER BY d.status) FROM deal_counts d), '[]'),
                'reservationStatuses', coalesce((SELECT jsonb_agg(to_jsonb(r) ORDER BY r.status)
                    FROM reservation_counts r), '[]'),
                'inventory', (SELECT jsonb_build_object('totalStock', total, 'availableStock', available,
                    'heldStock', held, 'soldStock', sold) FROM inventory),
                'payments', (SELECT to_jsonb(p) FROM payments p),
                'waitlist', (SELECT jsonb_build_object('totalEntries', e.total_entries, 'offersIssued', o.issued,
                    'offersClaimed', o.claimed, 'offersExpired', o.expired)
                    FROM waitlist_entries_period e CROSS JOIN waitlist_offers_period o),
                'revenueByCurrency', coalesce((SELECT jsonb_agg(jsonb_build_object('currency', currency,
                    'confirmedOrders', orders, 'revenue', amount::text) ORDER BY currency) FROM revenue), '[]'),
                'trendCurrency', t.currency,
                'trends', (SELECT jsonb_agg(jsonb_build_object('startsAt', k.bucket,
                    'reservations', coalesce(r.count, 0), 'revenue', CASE WHEN t.currency IS NOT NULL
                        THEN coalesce(o.amount, 0)::text END) ORDER BY k.bucket)
                    FROM buckets k LEFT JOIN reservation_trend r ON r.bucket = k.bucket
                        LEFT JOIN revenue_trend o ON o.bucket = k.bucket),
                'topDeals', coalesce((SELECT jsonb_agg(jsonb_build_object('dealId', d.id, 'dealTitle', d.title,
                    'confirmedOrders', r.orders, 'revenueByCurrency', (SELECT jsonb_agg(jsonb_build_object(
                        'currency', s.currency, 'confirmedOrders', s.orders, 'revenue', s.amount::text)
                        ORDER BY s.currency) FROM ranking_revenue s WHERE s.deal_id = d.id))
                    ORDER BY r.orders DESC, d.id) FROM rankings r JOIN scoped_deals d ON d.id = r.deal_id), '[]')
            )::text AS "Value"
            FROM bounds b CROSS JOIN trend_currency t
            """).SingleAsync(cancellationToken);

        var report = JsonSerializer.Deserialize<AnalyticsReport>(payload, JsonSerializerOptions.Web)!;
        return report with
        {
            ObservedAt = report.ObservedAt.ToUniversalTime(),
            Period = report.Period with { From = report.Period.From.ToUniversalTime(), To = report.Period.To.ToUniversalTime() },
            Deal = report.Deal is { } deal
                ? deal with { GoLiveAt = deal.GoLiveAt.ToUniversalTime(), FirstSoldOutAt = deal.FirstSoldOutAt?.ToUniversalTime() }
                : null,
            Trends = report.Trends.Select(point => point with { StartsAt = point.StartsAt.ToUniversalTime() }).ToArray()
        };
    }
}
