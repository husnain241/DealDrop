# Logical database design

Use PostgreSQL snake_case identifiers and EF Core migrations. All fields are required unless marked nullable (`?`). Below, `id` means `uuid` / C# `Guid`, `time` means UTC `timestamptz`, `money` means `numeric(18,2)` / `decimal`, and `status` means `varchar` with an explicit allowed-value check. Quantities and counters are integers. Currency is `varchar(3)`.

## DealDrop database

| Table | Columns and keys |
| --- | --- |
| `users` | `id` PK, `email` varchar, `normalized_email` varchar unique, `user_name` varchar, `normalized_user_name` varchar unique, `password_hash` text, `full_name` text, `is_active` boolean, `created_at` time, `updated_at` time, `deactivated_at` time? |
| `roles` | `id` PK, `name` varchar, `normalized_name` varchar unique |
| `user_roles` | `user_id` FK → users, `role_id` FK → roles, composite PK, unique `user_id` |
| `sessions` | `id` PK, `user_id` FK → users, `session_token_hash` text unique, `created_at` time, `expires_at` time, `revoked_at` time? |
| `deals` | `id` PK, `created_by_user_id` FK → users, `title` varchar(200), `description` text, `image_url` text, `original_price` money, `deal_price` money, `currency`, `go_live_at` time, `end_at` time, `customer_limit` integer, `hold_duration_seconds` integer, `status`, `created_at` time, `updated_at` time |
| `deal_inventory` | `deal_id` PK/FK → deals, `total_stock` integer, `available_stock` integer, `held_stock` integer, `sold_stock` integer, `updated_at` time |
| `reservations` | `id` PK, `deal_id` FK → deals, `customer_id` FK → users, `quantity` integer, `unit_price` money, `currency`, `status`, `created_at` time, `expires_at` time, `updated_at` time, `confirmed_at` time?, `cancelled_at` time?, `expired_at` time? |
| `reservation_status_history` | `id` PK, `reservation_id` FK → reservations, `previous_status` status?, `new_status` status, `actor_user_id` nullable FK → users, `actor_type` varchar, `reason` text, `created_at` time |
| `payment_attempts` | `id` PK, `reservation_id` FK → reservations, `provider_key` varchar unique, `provider_charge_id` id? unique, `amount` money, `currency`, `status`, `card_last_four` varchar(4)?, `mock_scenario` varchar, `failure_reason` text?, `reconciliation_attempts` integer, `next_reconciliation_at` time?, `created_at` time, `updated_at` time, `completed_at` time? |
| `orders` | `id` PK, `reservation_id` unique FK → reservations, `payment_attempt_id` id unique, `total_amount` money, `currency`, `created_at` time. Composite FK `(reservation_id, payment_attempt_id)` → `payment_attempts(reservation_id, id)` |
| `stock_ledger` | `id` PK, `deal_id` FK → deals, `reservation_id` nullable FK → reservations, `actor_user_id` nullable FK → users, `actor_type` varchar, `movement_type` varchar, `total_delta`, `available_delta`, `held_delta`, `sold_delta` (integer), `reason` text, `created_at` time |
| `idempotency_records` | `id` PK, `user_id` FK → users, `operation` varchar, `idempotency_key` varchar, `request_fingerprint` text, `reservation_id` nullable FK → reservations, `payment_attempt_id` nullable FK → payment_attempts, `response_status` integer?, `response_body` jsonb?, `created_at` time. Unique `(user_id, operation, idempotency_key)` |

All FK identifiers use UUID. Preserve required ASP.NET Core Identity metadata and supporting tables. Unique `user_id` in `user_roles` permits at most one role. Account creation and role changes must ensure exactly one business role under the proposed single-role policy. Create inventory alongside each deal to ensure exactly one inventory row. Orders require approved payments and a matching reservation, with a unique referenced pair `(reservation_id, id)` on payment attempts.

## Independent payment mock database

| Table | Columns and keys |
| --- | --- |
| `charges` | `id` PK, `idempotency_key` varchar unique, `reservation_reference` id, `amount` money, `currency`, `status`, `card_last_four` varchar(4)?, `scenario` varchar, `resolved_outcome` status (Approved or Declined), `request_fingerprint` text, `created_at` time, `resolve_at` time?, `completed_at` time? |

Cross-database references are opaque identifiers. Optional `waitlist_entries`, `waitlist_offers` and `notifications` are deferred until mandatory work is verified.

```mermaid
erDiagram
  USERS ||--o{ SESSIONS : has
  USERS ||--|| USER_ROLES : assigned
  ROLES ||--o{ USER_ROLES : grants
  USERS ||--o{ DEALS : creates
  USERS ||--o{ RESERVATIONS : places
  USERS ||--o{ IDEMPOTENCY_RECORDS : owns
  USERS |o--o{ STOCK_LEDGER : acts
  USERS |o--o{ RESERVATION_STATUS_HISTORY : acts
  DEALS ||--|| DEAL_INVENTORY : tracks
  DEALS ||--o{ RESERVATIONS : receives
  DEALS ||--o{ STOCK_LEDGER : records
  RESERVATIONS |o--o{ STOCK_LEDGER : explains
  RESERVATIONS ||--o{ RESERVATION_STATUS_HISTORY : records
  RESERVATIONS ||--o{ PAYMENT_ATTEMPTS : has
  RESERVATIONS ||--o| ORDERS : completes
  PAYMENT_ATTEMPTS ||--o| ORDERS : funds
  RESERVATIONS |o--o{ IDEMPOTENCY_RECORDS : links
  PAYMENT_ATTEMPTS |o--o{ IDEMPOTENCY_RECORDS : links
  CHARGES {
    uuid id PK
    varchar idempotency_key UK
    uuid reservation_reference
  }
```

## Constraints and indexes

- Enforce non-negative stock, `total_stock = available_stock + held_stock + sold_stock`, and `total_delta = available_delta + held_delta + sold_delta`.
- Enforce positive reservation quantity and monetary amounts, deal price below original price, end time after go-live, and reservation expiry after creation.
- Enforce positive customer limits and hold durations. Validate that reservation-linked ledger entries refer to a reservation for the same deal and that a Pay idempotency record's linked attempt belongs to its linked reservation.
- Check status values against the deal, reservation and payment [state machines](business-rules.md). Use partial unique indexes on `payment_attempts(reservation_id)` for Pending and Approved separately.
- Pending attempts must have a reconciliation due time so a crash immediately after the claim leaves discoverable work. Orders reference Approved attempts through the shared payment finalization transaction.
- Restrict deletion of transactional and audit records. Deactivate users. Deny the runtime database account update and delete privileges on the stock ledger.

| Table | Required lookup indexes |
| --- | --- |
| deals | `(status, go_live_at)`, `(status, end_at)`, `(created_by_user_id)` |
| reservations | `(deal_id, customer_id, status)`, `(expires_at)` for Held, `(customer_id, created_at)`, `(deal_id, created_at)` |
| payment_attempts | `(next_reconciliation_at)` for Pending, `(reservation_id)` |
| stock_ledger | `(deal_id, created_at)` |
| reservation_status_history | `(reservation_id, created_at)` |
| sessions | `(user_id)`, `(expires_at)` |
| charges | `(resolve_at)` for Pending |

Use constraint-backed indexes where they cover the same lookup. Normalize identities, roles, reservations, attempts and orders into separate tables. Store inventory balances for efficient writes and reads alongside independently summable ledger entries. Preserve reservation prices, charge amounts and order totals as historical snapshots. Status history, the ledger and replay responses preserve audit and replay data.

Per-deal reconciliation joins the authorized deal to its inventory row and two grouped subqueries. One sums the four stock ledger deltas and counts initial movements. The other sums Held and PaymentPending quantities separately from Confirmed quantities. PostgreSQL uses one MVCC snapshot and supplies the statement timestamp. The SELECT takes no row locks and uses 64-bit aggregates. Existing indexes with a `deal_id` prefix support both aggregates, and the inventory primary key supports the inventory join. The ledger aggregate scans all movements for the selected deal, so its cost grows with that deal's history.

Analytics materializes the authorized deal selection and aggregates reservations, attempts, and orders separately in one SELECT. The reservation deal/date index and the attempt and order reservation keys support scoped joins. PostgreSQL may choose sequential scans for broad Admin ranges or small tables. The response has at most 367 daily or 54 weekly buckets, a single currency per revenue trend, and ten ranked deals. Currency totals use PostgreSQL numeric sums. A per-deal request reads that deal's full stock ledger to identify a reliable first sell-out. Global event counts and current pending payments still scale with the number of selected deals and their activity.

Each Compose database has a migration role and a runtime role. The migration role creates and owns schema objects in its assigned database. The runtime role can connect and use the schema. The initial migrations read the runtime login from the migration session's `dealdrop.runtime_role` setting and grant explicit table and sequence permissions. Runtime access to the stock ledger and reservation status history is limited to `SELECT` and `INSERT`. EF uses the separate `public.__ef_migrations_history` table in each database, which remains under the migration role.

The database enforces at most one business role per user and one inventory row per deal. Creation use cases populate those rows as part of their transactions. An order's composite foreign key enforces reservation and payment-attempt consistency. Payment approval is enforced by the domain and coordinated in the finalization transaction. Reserve uses the existing unique idempotency key index to serialize claims and the deal row lock to serialize stock and allocation checks. The Worker uses the existing partial Held expiry index for candidate discovery. The reservation milestone requires no schema change.
