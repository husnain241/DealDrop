# REST API design

The main API uses `/api/v1`. PaymentMock exposes its own internal routes. Resource paths use UUIDs unless specified otherwise. Use camelCase JSON, ISO 8601 UTC timestamps, DTOs and pagination for collections.

## Main endpoints

| Method and path | Permission and purpose |
| --- | --- |
| POST /auth/register | Public, create Customer account |
| POST /auth/login | Public, rate limited, establish session |
| POST /auth/logout | Authenticated, revoke current session |
| GET /auth/me | Authenticated, read current user |
| GET /auth/csrf | Public, bootstrap anti-CSRF token |
| GET /users | Admin, list users |
| GET /users/{id} | Admin, read user |
| POST /users/staff | Admin, create staff account |
| PATCH /users/{id}/role | Admin, change role and revoke affected sessions |
| PATCH /users/{id}/status | Admin, change active status and revoke sessions on deactivation |
| GET /deals | Public, list upcoming and live deals, with optional current sold-out deals |
| GET /deals/{id} | Public, read upcoming, live or currently sold-out deal |
| GET /staff/deals | Admin all, Deal Manager own |
| GET /staff/deals/{id} | Admin all, Deal Manager own |
| POST /staff/deals | Admin or Deal Manager creates a Draft and its initial stock |
| PUT /staff/deals/{id} | Admin all and Deal Manager own, edit Draft details |
| POST /staff/deals/{id}/schedule | Staff with deal access and valid Draft transition |
| POST /staff/deals/{id}/stock-adjustments | Admin only, adjust total and available stock on a Draft or unended published deal |
| POST /deals/{id}/reservations | Customer, reserve units with idempotency key |
| POST /deals/{id}/waitlist | Customer, join the waitlist using an idempotency key |
| GET /deals/{id}/waitlist | Customer, read own latest entry for the deal |
| GET /waitlist | Customer, list own entries |
| GET /waitlist/offers | Customer, count own currently claimable offers |
| POST /waitlist/{entryId}/claim | Customer, claim an owned offer and receive the reservation |
| DELETE /waitlist/{entryId} | Customer, leave an owned entry or decline its offer |
| GET /reservations/me | Customer, list own reservations |
| GET /reservations/{id} | Customer, read owned reservation |
| GET /reservations/{id}/history | Customer, read owned reservation history |
| POST /reservations/{id}/cancel | Customer, cancel eligible owned hold |
| GET /staff/reservations | Admin all, Deal Manager for own deals |
| GET /staff/reservations/{id} | Admin all, Deal Manager for own deals |
| POST /reservations/{id}/payments | Customer, pay eligible owned hold with idempotency key |
| GET /reservations/{id}/payments | Customer, list payment attempts for owned reservation |
| GET /payments/{id} | Customer, read payment for owned reservation |
| GET /orders/me | Customer, list own orders |
| GET /orders/{id} | Customer, read owned order |
| GET /staff/deals/{id}/inventory | Admin all, Deal Manager own |
| GET /staff/deals/{id}/ledger | Admin all, Deal Manager own |
| GET /staff/deals/{id}/inventory/reconciliation | Admin all, Deal Manager own |
| GET /staff/analytics/overview | Admin all, Deal Manager own |
| GET /staff/deals/{id}/analytics | Admin any, Deal Manager own |
| GET /staff/deals/{id}/waitlist | Admin any, Deal Manager own, list entries for the deal |
| GET /health | Operational probe, minimal status |

## PaymentMock endpoints

| Method and path | Permission and purpose |
| --- | --- |
| POST /charges | Authorized internal caller, create or replay a charge |
| GET /charges/{idempotencyKey} | Authorized internal caller, look up charge status |
| GET /health | Operational probe, minimal status |

| Test card | Scenario |
| --- | --- |
| 4242 4242 4242 4242 | Approved |
| 4000 0000 0000 0002 | Declined |
| 4000 0000 0000 0119 | Timeout response delayed 15 seconds |

Reject all other card numbers. The main API maps the recognized cards to the internal pairs `Approved/4242`, `Declined/0002` and `Timeout/0119`. PaymentMock requires the private `X-PaymentMock-Key` header and a server-generated lowercase UUID without hyphens as the provider idempotency key. POST uses the `Idempotency-Key` header and carries `reservationId`, `amount`, `currency`, `scenario`, and `cardLastFour`. Both calls return `id` and `status` on success. Lookup returns `404` when the key is missing. An altered request for an existing key returns `409`.

PaymentMock commits its outcome and deadline before any response delay. The timeout card resolves to Approved after 15 seconds. Optional load-test randomization applies to the Approved scenario. The Declined and Timeout scenarios keep their fixed outcomes. Replays and lookups resolve a due charge from its persisted outcome.

## Example payloads

Registration request for `POST /api/v1/auth/register`. The API assigns the Customer role.

```json
{"fullName":"Sample Customer","email":"customer@example.test","password":"example-only-passphrase"}
```

Reservation request for `POST /api/v1/deals/{id}/reservations` with header `Idempotency-Key: sample-reserve-01`.

```json
{"quantity":2}
```

Illustrative `201 Created` response.

```json
{"id":"1fb3614a-e206-4d20-a8fb-f376ea67f614","quantity":2,"status":"Held","expiresAt":"2026-12-04T12:05:00Z","unitPrice":12.50,"currency":"USD"}
```

Payment request for `POST /api/v1/reservations/{id}/payments` with header `Idempotency-Key: sample-pay-01`.

```json
{"testCardNumber":"4000000000000119"}
```

Illustrative `202 Accepted` response. Use its payment ID to query current status.

```json
{"id":"2273992d-5979-4d89-8300-dba0d223d206","status":"Pending"}
```

Example Problem Details response.

```json
{"type":"about:blank","title":"Insufficient stock","status":409,"code":"INSUFFICIENT_STOCK","traceId":"example-trace-id"}
```

Examples are illustrative, including currency. The server derives identity from the session, uses server-side prices and currency, calculates amounts and determines expiration. Validate required fields, formats, quantities, supported test cards and keys at the boundary. Check ownership, stock, limits, resource state and deadlines in the relevant use case. Require anti-CSRF protection for state-changing requests.

## Response and error conventions

| Status | Meaning and applicable error codes |
| --- | --- |
| 200 | Successful read or approved payment |
| 201 | Resource created |
| 202 | Payment pending |
| 204 | Successful logout or CSRF bootstrap |
| 400 | `VALIDATION_FAILED`, `CSRF_VALIDATION_FAILED`, `INVALID_TEST_CARD` |
| 401 | `UNAUTHENTICATED` for missing or invalid sessions, `INVALID_CREDENTIALS` for failed login |
| 403 | `FORBIDDEN` |
| 404 | `RESOURCE_NOT_FOUND`, including concealed resources |
| 409 | `EMAIL_ALREADY_EXISTS`, `ADMIN_STATE_CONFLICT`, `DEAL_NOT_LIVE`, `INSUFFICIENT_STOCK`, `CUSTOMER_LIMIT_EXCEEDED`, `HOLD_EXPIRED`, `INVALID_STATE_TRANSITION`, `PAYMENT_ALREADY_PENDING`, `IDEMPOTENCY_CONFLICT` |
| 413 | REQUEST_TOO_LARGE |
| 422 | `PAYMENT_DECLINED` after definitive decline |
| 429 | `RATE_LIMIT_EXCEEDED` |
| 503 | `SERVICE_UNAVAILABLE` |

Use Problem Details with a machine-readable `code` and `traceId`. Keep internal exceptions and sensitive details private.

## Deal management

Create returns `201 Created` with a `Location` for the staff detail resource. Parsed timestamps are normalized to UTC. Create and edit use the same fields, with `totalStock` required only on create. Submit timestamps with an explicit UTC or numeric offset.

```json
{"title":"Travel mug","description":"Insulated stainless steel","imageUrl":"https://example.test/mug.png","originalPrice":40.00,"dealPrice":25.00,"currency":"USD","totalStock":50,"goLiveAt":"2026-12-10T10:00:00Z","endAt":"2026-12-10T14:00:00Z","customerLimit":2,"holdDurationSeconds":300}
```

Send an empty POST for scheduling. For a stock adjustment, send `{"quantityDelta":-5,"reason":"Five units removed after a count"}`. A successful edit, schedule or adjustment returns the updated staff DTO. The public deal DTO has the display and commercial fields, `id`, `status`, and `availableStock`. The staff DTO adds `createdByUserId`, `createdAt`, `updatedAt`, and `inventory` alongside the nested `deal`. The inventory endpoint returns the four stock balances and `updatedAt`. Ledger entries contain movement and actor metadata, the four deltas, reason and creation time.

Lists and ledger accept `page` and `pageSize`, defaulting to 1 and 20, with a maximum page size of 100. Responses contain `items`, `page`, `pageSize`, and `totalCount`. Deals sort by go-live time and ID. The ledger sorts by creation time and ID. Public reads hide Draft and Ended deals and use database time when calculating effective status. Sold-out details remain visible until the end deadline. Add `includeSoldOut=true` to include those deals in the public list. Waitlist ledger movements expose `waitlistEntryId`.

Staff mutations require the current CSRF token. Missing sessions return `401`, forbidden roles return `403`, and a Deal Manager receives `404` for a deal they do not own. Invalid state transitions and conflicting stock balances return `409` with `INVALID_STATE_TRANSITION`, `INSUFFICIENT_STOCK`, or `STOCK_LIMIT_EXCEEDED`. Invalid fields, unrecognized request members and failed CSRF checks return `400`.

## Idempotency

Require `Idempotency-Key` on Reserve, Pay and waitlist join. Scope keys by authenticated user and operation. Fingerprint the target and material request fields using a representation safe to persist. Reserve commits its replay response with the hold. A matching repeat replays the recorded result without new side effects. The same key with different input returns `409 IDEMPOTENCY_CONFLICT`. Serialize concurrent claims at the database. Payment duplicates reuse the persisted attempt and provider key, including during an uncertain result. A deliberate retry after definitive decline uses a new key.

Authenticate and enforce resource access before returning stored data. Resolve an existing authorized replay before checking mutable eligibility such as stock, hold expiry or reservation status. A payment made with a different key cannot bypass the reservation's existing pending or approved attempt. A transport failure after the payment claim commits leaves the attempt pending and returns `202` when the API can respond.

## Reservation management

Reserve accepts exactly one `Idempotency-Key` with 1 to 128 characters from `A–Z`, `a–z`, `0–9`, `.`, `-`, `_` and `:`. Keys are case-sensitive and scoped to the authenticated customer and operation. Successful creation and replay return `201`, the original receipt shown above, and a `Location` header for the reservation. A replay still returns the original receipt after cancellation or expiry. Fetch the reservation to see its current state. Rejected attempt transactions roll back their new key claims, so the client can retry without a stored rejection.

Customer detail and staff detail return the reservation ID, deal ID, customer ID, quantity, status, unit price, currency, creation time, hold deadline, last update, and terminal timestamps where applicable. The customer and staff lists accept `page` and `pageSize` and order newest first. Customer history starts with `Held` and a null previous status, includes actor and reason, and accepts the same paging parameters. Lists and history default to page 1 and size 20 and accept sizes up to 100.

An empty cancellation POST returns `200` with the cancelled reservation. Repeat cancellation and attempts to cancel pending or confirmed reservations return `409 INVALID_STATE_TRANSITION`. An expired hold returns `409 HOLD_EXPIRED` and stays allocated until the Worker releases it. Customer and staff access follows the role and ownership rules above. A resource outside the caller’s ownership or a Draft deal submitted for reservation returns `404`. Both customer mutations require CSRF protection.

## Waitlist management

Send an empty join POST with the same idempotency key syntax as Reserve. A new entry returns `201`. A second join with a different key while an entry is already Waiting or Offered returns that entry with `200`. Replaying a join key returns its original status and body. Read the deal's waitlist endpoint to see the entry's latest state. Reusing the key on a different deal returns `409 IDEMPOTENCY_CONFLICT`.

An entry includes `id`, `dealId`, `dealTitle`, `imageUrl`, `status`, `createdAt`, `offeredAt`, `offerExpiresAt`, `claimedAt`, `reservationId`, `updatedAt`, `queuePosition`, and `reason`. A waiting entry can expose its one-based position without identifying any other Customer. Staff entries also include `customerId`. Customer and staff lists use the standard paging contract. Add `activeOnly=true` to the customer list to request active entries. The offers count endpoint returns `{ "count": 2 }`, counting offers that remain claimable by time.

Send an empty claim POST while the entry is Offered and before both the offer and deal deadlines. A successful claim returns `200` with the standard reservation detail DTO. Once claimed, repeating the request returns the linked reservation with its current status and original hold deadline. DELETE returns `200` with the entry after leaving or declining. Repeating DELETE for a Cancelled or Expired entry returns that entry. Manage a Claimed entry through its linked reservation. Use a new join key to rejoin when eligible.

This API uses the standard Problem Details and CSRF conventions. Mutations require a valid Customer session and antiforgery token. Unauthorized roles receive `403`. A missing or out-of-scope entry or deal returns `404`. Conflicts return `409` with `DEAL_NOT_LIVE`, `WAITLIST_NOT_SOLD_OUT`, `CUSTOMER_LIMIT_EXCEEDED`, `WAITLIST_OFFER_EXPIRED`, or `WAITLIST_OFFER_UNAVAILABLE`, depending on the state and operation. Admin can read any deal's staff list. Deal Managers can read only their own deals. [Waitlist transitions and eligibility](business-rules.md#waitlist-and-exclusive-offers)

## Payment management

Pay uses the same key syntax as Reserve, with a separate per-Customer scope. The request accepts only `testCardNumber`. A successful claim persists the payment and recovery parameters before contacting PaymentMock. Approval returns `200` with the payment. Definitive decline returns `422 PAYMENT_DECLINED`. When the outcome is uncertain or a matching request arrives while the original is still running, Pay can return `202` with a Pending payment and a `Location` for its current status. The first committed response is immutable and replays with its original status and body, including a `202` after reconciliation. Use GET for current state.

Payment reads return `id`, `reservationId`, `status`, `amount`, `currency`, `cardLastFour`, `createdAt`, and `completedAt`. Orders expose `id`, `reservationId`, `paymentAttemptId`, `totalAmount`, `currency`, and `createdAt`. Lists use the same paging contract as reservations. Each endpoint requires a Customer session and scopes records to that Customer. Pay also requires CSRF protection.

An owned reservation with zero payment attempts returns `200` with `items: []` and `totalCount: 0`. A missing reservation and a reservation owned by another Customer both return `404 RESOURCE_NOT_FOUND`.

Angular retrieves the reservation and payment history when checkout opens or reloads. It polls pending payments at three-second intervals and uses the resulting server state to show approval or decline. It resends an uncertain request only after the Customer chooses to retry. For that recovery, the current tab can retain the request key, mock scenario, and known payment ID. Payment requests send only the test card field. Before a payment exists, the displayed total comes from the reservation's quantity and unit price. The API determines the charged amount.

## Inventory reconciliation

`GET /api/v1/staff/deals/{id}/inventory/reconciliation` returns a fresh read-only report. The previously documented `/api/v1/staff/deals/{id}/reconciliation` is an alias. Responses carry `Cache-Control: no-store`. Both routes are described in OpenAPI.

| Field | Meaning |
| --- | --- |
| `dealId`, `dealTitle` | Authorized deal reference and display title |
| `actual`, `expected`, `differences` | Balances with `totalStock`, `availableStock`, `heldStock`, and `soldStock`. Expected is the sum of all ledger movements. Difference is actual minus expected. Actual and differences are `null` if the inventory record is missing. |
| `reservationTotals` | `heldStock` for Held and PaymentPending reservations, including unreleased overdue holds, and `soldStock` for Confirmed reservations |
| `outstandingOfferStock` | One held unit for each Offered waitlist entry, including unreleased overdue offers |
| `invariants` | `inventoryPresent`, `totalBalances`, `quantitiesNonNegative`, `ledgerInitialized`, `ledgerMatchesInventory`, `heldMatchesReservations`, and `soldMatchesReservations`. The held invariant includes outstanding offer stock. Checks that need a missing inventory record return `null`. |
| `isConsistent`, `discrepancies` | Overall boolean result and explanations for failed checks. Discrepancy reports also return HTTP 200. |
| `reconciledAt` | UTC PostgreSQL statement timestamp |

Quantity fields in this report are base-10 integer strings so clients can preserve 64-bit precision. An empty ledger sums to zero, and the initialization check still fails. Admins can run the report for any deal, and Deal Managers can run it for their own deals. The usual Problem Details codes apply. A missing or out-of-scope deal returns 404, a Customer returns 403, and a missing or revoked session returns 401.

## Staff analytics

`GET /api/v1/staff/analytics/overview` aggregates the caller's accessible deals. `GET /api/v1/staff/deals/{id}/analytics` reports on one accessible deal. Both responses use `Cache-Control: no-store`. Admins can report across all deals. Deal Managers aggregate their own deals before any metrics, trends, or rankings are calculated. A Customer receives 403. Missing or revoked sessions receive 401. A missing or out-of-scope deal ID returns 404, including when supplied as an overview filter.

| Query parameter | Behavior |
| --- | --- |
| `from`, `to` | Supply both ISO 8601 UTC timestamps using `Z` or `+00:00`, with up to six fractional digits. Include `from` and exclude `to`. The range must be positive, start in 1970 or later, end before year 9999, and cover at most 366 days. With both omitted the API uses 30 UTC calendar days through the current database day. |
| `dealId`, `status` | Narrow the overview by deal and effective lifecycle state at query time. State names are case-sensitive. The per-deal route uses its ID. It accepts an identical query ID and rejects a status filter. |
| `granularity` | `day` by default, or `week`. Buckets begin at UTC midnight, with weeks starting on Monday. The first and last buckets can be partial. |
| `trendCurrency` | Optional three-letter currency code for the revenue trend alone. By default the API selects the currency with the most confirmed orders, with ties broken by currency code. |

Invalid filters return 400 Problem Details. The response contains `observedAt`, the applied `period`, selected `deal` metadata when a deal ID is present, counts, rates, inventory balances, `revenueByCurrency`, `trendCurrency`, `trends`, and up to ten `topDeals`. Trend buckets include zero activity and expose their UTC start as `startsAt`. Monetary quantities are base-10 strings grouped by currency. Per-deal first sell-out uses reliable ledger history and can be `null`. Detailed definitions are in the [analytics business rules](business-rules.md#staff-analytics).

The response also includes `waitlist` with `totalEntries`, `offersIssued`, `offersClaimed`, and `offersExpired`, plus `offerClaimConversionRate`. This percentage uses issued offers in the selected dates as the denominator and is `null` when no offers were issued. Reservation counts and confirmed orders are calculated independently.

## Browser authentication

Use relative URLs from the Angular origin over HTTPS. Before registration or login, call `GET /api/v1/auth/csrf`. The response is `204` with a protected antiforgery cookie and a readable `XSRF-TOKEN` cookie. Send the current token as `X-XSRF-TOKEN` on browser mutations. Call the bootstrap endpoint again after successful login and after successful logout so the request token is issued for the new identity.

- Registration returns `201` and a user DTO. Log in separately.
- Send `{"email":"customer@example.test","password":"example-only-passphrase"}` to login. A successful response is `200` with the safe user DTO and an opaque session cookie. The DTO fields are `id`, `fullName`, `email`, `role`, and `isActive`.
- `GET /auth/me` returns the same DTO for a valid session. Protected requests with an invalid, expired, or revoked session return `401`.
- Logout returns `204` after revoking the session and clearing its cookie. Replaying the revoked credential returns `401`.
- `GET /users` accepts `page`, `pageSize`, `role`, and `isActive`. The response contains `items`, `page`, `pageSize`, and `totalCount`.
- Staff creation accepts `fullName`, `email`, `password`, and `role` (`Admin` or `DealManager`). The role and status patches accept `{"role":"DealManager"}` and `{"isActive":false}`, respectively.

Registration and login share limits of 30 requests per client and eight per normalized identifier per minute. Password work uses a shared two-request concurrency budget. The credential endpoints limit bodies to 8 KiB. Oversized requests return `413` and rate-limited requests return `429`. Common problem codes include `VALIDATION_FAILED`, `CSRF_VALIDATION_FAILED`, `INVALID_CREDENTIALS`, `UNAUTHENTICATED`, `FORBIDDEN`, `RESOURCE_NOT_FOUND`, `EMAIL_ALREADY_EXISTS`, `ADMIN_STATE_CONFLICT`, and `SERVICE_UNAVAILABLE`.
