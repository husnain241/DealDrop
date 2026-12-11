# Business rules

## Deal lifecycle

```mermaid
stateDiagram-v2
  [*] --> Draft
  Draft --> Scheduled: schedule
  Scheduled --> Live: activation due and stock available
  Scheduled --> SoldOut: activation due and no stock
  Live --> SoldOut: available reaches zero
  SoldOut --> Live: stock available before end
  Scheduled --> Ended: end reached
  Live --> Ended: end reached
  SoldOut --> Ended: end reached
  Ended --> [*]
```

Reject invalid transitions and apply time checks even when scheduled processing lags. Existing eligible holds may be paid after the deal ends. The Worker polls for due transitions every five seconds. Public reads calculate effective availability and lifecycle status from database time and exclude ended deals immediately. Manual ending remains open.

Admin and Deal Manager can create, edit Draft details, and schedule a Draft with a future start. Admin has access across owners and Deal Manager access is limited to owned deals. All detail fields become immutable once scheduled. The schedule and the same editing restriction apply to a deal that activates directly into SoldOut.

## Reservation and payment lifecycle

```mermaid
stateDiagram-v2
  [*] --> Held: create
  Held --> PaymentPending: claim before expiry
  Held --> Cancelled: eligible customer cancellation
  Held --> Expired: reach deadline
  PaymentPending --> Confirmed: definitive approval
  PaymentPending --> Held: decline before expiry
  PaymentPending --> Expired: decline at or after expiry
  Confirmed --> [*]
  Cancelled --> [*]
  Expired --> [*]
```

```mermaid
stateDiagram-v2
  [*] --> Pending
  Pending --> Pending: timeout or uncertainty
  Pending --> Approved: definitive approval
  Pending --> Declined: definitive decline
  Approved --> [*]
  Declined --> [*]
```

Only eligible Held reservations can start payment. The decision uses PostgreSQL time after the deal, reservation and session locks. A decision strictly before the deadline can commit the protected claim while retaining those locks. Cancellation is prohibited during PaymentPending. Decline leaves the original expiry unchanged, and intentional retry after definitive decline requires a new idempotency key. Refunds and confirmed-order cancellations are outside MVP scope. Pending attempts retain stock even after expiry or when reconciliation retries accumulate.

## Waitlist and exclusive offers

```mermaid
stateDiagram-v2
  [*] --> Waiting: join sold-out deal
  Waiting --> Offered: allocate available stock in FIFO order
  Waiting --> Cancelled: customer leaves, eligibility changes or deal ends
  Offered --> Claimed: intended customer claims before cutoff
  Offered --> Expired: offer deadline or deal end reached
  Offered --> Cancelled: customer declines or loses eligibility
  Claimed --> [*]
  Expired --> [*]
  Cancelled --> [*]
```

An active Customer with unused capacity can join a published, sold-out deal before its end time. A Customer may have one Waiting or Offered entry per deal. FIFO orders entries by the PostgreSQL creation timestamp, then the database-generated queue sequence. Queue positions are one-based among waiting entries. Offers allocate one unit at a time to the next eligible Customer until available stock or the queue is exhausted. A Customer who is inactive, lacks the Customer role, or has exhausted their deal limit cannot receive or retain an exclusive allocation. The processor resolves ineligible entries so they cannot block promotion.

An offer lasts five minutes by default, capped at the deal end. Claim requires the intended Customer's active session and a database decision time strictly earlier than both deadlines. It can succeed on a SoldOut deal because its unit is already held. Claim creates an ordinary reservation at the current deal price with the deal's full standard hold duration. Existing reservation and payment deadlines apply from then on, including after the deal ends.

Account deactivation or loss of the Customer role blocks claim through session revalidation. Waitlist processing closes the ineligible entry and releases any outstanding allocation for the next eligible Customer.

The Customer may leave while Waiting or decline while Offered. Decline and expiry release the exclusive unit and make it available to the next eligible entry. Claimed, Expired and Cancelled entries are retained as history. A Customer may rejoin with a new key when the deal is still sold out and the Customer has capacity. Rejoining creates a new entry at the tail of the queue. A replay with the original join key resolves the original entry. Repeated claims resolve the same reservation and deadline. Repeating a leave request addresses the original entry and cannot cancel a later rejoin.

## Inventory and allocation

| Movement | Total | Available | Held | Sold |
| --- | --- | --- | --- | --- |
| Initialize | +quantity | +quantity | 0 | 0 |
| Reserve | 0 | −quantity | +quantity | 0 |
| Cancel or expire | 0 | +quantity | −quantity | 0 |
| Confirm | 0 | 0 | −quantity | +quantity |
| Adjust | signed change | same signed change | 0 | 0 |
| WaitlistOffer | 0 | −1 | +1 | 0 |
| WaitlistRelease | 0 | +1 | −1 | 0 |
| WaitlistClaim | 0 | 0 | 0 | 0 |

Balances remain non-negative and total equals available plus held plus sold. Sum ledger deltas from zero, including initialization, to reproduce all balances. Release held units exactly once. Count Held, PaymentPending and Confirmed reservations and outstanding waitlist offers toward a customer's limit, including expired-by-clock allocations until release commits. A claim transfers its unit into Held reservation ownership with zero stock delta. Persist history with each reservation state change.

Initialization may record zero units, so a deal can start with empty inventory. A stock adjustment requires a nonzero delta.

Admin may adjust stock on Draft, Scheduled, Live or SoldOut deals. Published deals become ineligible at their end deadline. An adjustment changes only total and available stock and records a reason and the authenticated actor. Reject any adjustment that would make available stock negative or overflow the supported integer total.

Create the initial Held history entry with a null previous status. Update deal state in the same stock transaction when a movement crosses the sold-out threshold. The end deadline takes precedence over activation or reopening. Run reconciliation against a consistent database snapshot of balances and ledger totals so concurrent commits cannot create a false discrepancy.

Reconciliation compares each actual balance against all ledger movements, using actual minus expected for differences. It checks that the actual inventory row exists, quantities are non-negative, total equals available plus held plus sold, and the ledger contains exactly one initial stock movement. Compare actual held stock with Held and PaymentPending reservation quantities plus one unit per Offered waitlist entry. Include outstanding allocations until release commits. Following a claim, the allocation is represented by its reservation. Compare actual sold stock with the sum in Confirmed reservations. The report leaves all source records intact. Investigate drift between the ledger, reservations, and balances as a data integrity issue. Use the existing Admin adjustment workflow for approved changes to available stock.

## Transactions and recovery

Use PostgreSQL Read Committed and `SELECT FOR UPDATE`. All inventory writers lock the deal row. Acquire locks in order: idempotency record when applicable, deal, reservation, payment attempt. Use deterministic ordering within each type. After acquisition, validate timing with `clock_timestamp()`, state, stock and customer allocation. Use bounded whole-transaction deadlock retries with the same idempotency keys.

1. Reserve claims or resolves the key, locks the deal, validates eligibility, creates the hold, moves stock, appends the ledger and history, saves the replay-safe response and commits.
2. In transaction A, resolve payment idempotency before checking whether a new claim is eligible. Validate ownership, hold state and deadline under the required locks. Atomically link the Pay key to the pending attempt, store the provider key, safe recovery parameters and initial reconciliation due time, then move the reservation to PaymentPending, append history and commit.
3. Submit the charge outside any database transaction. The proposed API timeout is five seconds. Return a pending result when the provider outcome is uncertain after transaction A succeeds.
4. Transaction B reacquires locks and validates the current attempt. Approval confirms the reservation, creates the order, moves held to sold and appends history and ledger. Definitive decline returns the reservation to Held or expires it and releases stock based on the original deadline. Reprocessing a finalized attempt must produce no duplicate side effects. Any update to an idempotency record follows the same lock order.
5. The Worker finds due pending attempts, queries the original provider key and safely resubmits identical parameters with that key after an authenticated provider response confirms that the charge is absent. Treat transport errors, timeouts and unavailable lookups as uncertain. API and Worker submissions may race, so the provider must claim the key atomically and retain the first outcome and deadline. Retry uncertainty with backoff and alert on prolonged uncertainty. Keep stock protected until the outcome is definitive.

Cancellation and expiration take the deal and reservation locks and recheck state before releasing stock. If a payment claim has committed, both leave the protected stock held. Expiration processes only Held reservations at or after their deadline.

Waitlist writes run under the same deal row lock as reservation and inventory writes. Join resolves its idempotency record before the deal lock. The deal lock serializes all entry transitions, allocation and ownership transfer. The customer write checks the current role and session and obtains database time before deciding eligibility. Stock release, positive adjustments and the ordinary reserve path process the queue under the deal lock, so an ordinary hold cannot take a unit ahead of an eligible waiter. Each inventory change, state transition and ledger entry commits together. The Worker also rediscovers persisted work in bounded polls, including expired offers and queues on ended deals, and rechecks each candidate after locking.

Reserve uses the database time at the decision point within the deal lock and records the configured hold duration from that time, even if an eligible hold outlasts the deal. Within the published window an exhausted deal returns `INSUFFICIENT_STOCK`. Outside the window it returns `DEAL_NOT_LIVE`. Customers see only their own reservations. Admin reads all, and Deal Managers read reservations for their own deals. Reserve and cancellation also recheck the current customer session after acquiring the business locks.

The Worker discovers a bounded set of Held reservations by the expiry index. It locks and rechecks one deal and reservation per transaction, skipping busy rows for a later poll. An expired Held reservation gets one release, state change, ledger entry and system history entry. It can reopen a SoldOut deal only before the deal ends. Cancellation after the hold deadline leaves the release to this job.

PaymentMock persists the chosen scenario, outcome and resolution deadline before responding. The Worker queries by provider key and resubmits only on a confirmed missing charge. It uses the same key, reservation amount and currency, and the stored scenario and last four digits. The pending index and next due time bound reconciliation work, and a committed due-time update gives each lookup or resubmission time to finish. Database locks serialize finalization even if two workers obtain the same definitive outcome.

After a restart, the Worker discovers overdue deals and holds from PostgreSQL and respects the persisted next reconciliation time for pending payments. A temporary database failure leaves recovery work available for a later poll. A provider outage leaves the payment and its stock protected. The Worker logs unresolved payments when a poll first observes them pending for at least one minute and on every tenth reconciliation attempt thereafter while they remain unresolved.

## Staff analytics

The report uses one PostgreSQL snapshot scoped to the caller's accessible deals. An optional status filter selects deals by their effective state at observation time, including their windows and available stock. The selected deals define the population for both current and period metrics.

| Metric | Definition and time source |
| --- | --- |
| Total deals and lifecycle breakdown | Count selected deals and group by effective lifecycle state at the PostgreSQL statement timestamp. The period does not filter deal creation time. |
| Total reservations and status breakdown | Count reservations created in the period by `reservations.created_at`, grouped by their status at observation time. These are current outcomes for a creation cohort. |
| Reservation conversion rate | Currently Confirmed reservations in the creation cohort divided by all reservations in that cohort. Held and PaymentPending are unresolved. Cancelled and Expired remain in the denominator. |
| Reservation expiration rate | Currently Expired reservations in the creation cohort divided by all reservations in that cohort. A hold overdue by the clock remains in its stored status until release commits. |
| Total waitlist entries | Count entries by `waitlist_entries.created_at` in the period. Each successful rejoin adds an entry. |
| Waitlist offers issued | Count entries by `waitlist_entries.offered_at` in the period, including subsequently declined or expired offers. |
| Waitlist offers claimed and expired | Count entries in the issuance cohort with current Claimed or Expired status, respectively. A terminal outcome may occur after the report's end date. An overdue offer contributes to expiry after its release commits. |
| Offer claim conversion | Claimed offers divided by all issued offers in the issuance cohort. Open, expired and declined offers remain in the denominator. Claims measure reservation creation. Confirmed orders and reservation conversion measure purchase outcomes. |
| Confirmed orders and revenue | Count orders and separately sum `orders.total_amount` for each currency in the period by `orders.created_at`, the timestamp persisted in the same transaction as confirmation. |
| Payment outcomes and failure rate | Count Approved and Declined attempts by `payment_attempts.completed_at` within the period. Failure rate is Declined divided by Approved plus Declined. Replayed requests reuse their stored attempt. A deliberate retry can add a separate attempt. |
| Pending payments | Count attempts currently Pending across the selected deals, including attempts created before the selected dates. |
| Inventory utilization | Sum current sold stock and divide by the sum of current total stock. Current available, held and sold balances use the inventory snapshot. Aggregate inventory is unavailable if any selected deal lacks a balance row. |
| Reservation trend | Count reservation creations per UTC bucket using `reservations.created_at`. |
| Revenue trend | Sum confirmed order amounts per UTC bucket using `orders.created_at` for one selected currency. Revenue totals continue to report every currency separately. |
| Top-performing deals | Rank up to ten deals by the number of confirmed orders in the period, breaking ties by deal ID. Report each deal's revenue grouped by currency. |
| First sell-out | Earliest ledger balance step during `[go_live_at, end_at)` that reduced positive available stock to zero. Duration is elapsed time from go-live. The result survives later reopening and is independent of the report dates. |

Rates are percentages rounded to two decimal places. A zero denominator gives N/A. The sell-out metric requires one InitialStock movement at the start of the ledger, at or before go-live. Same-timestamp waitlist ledger movements contribute to one net balance step. At most one ordinary movement can share a timestamp. Running availability must stay non-negative, and all four ledger totals must match the current inventory. A deal opening with zero available stock has no recorded exhaustion event at launch. Missing or unreliable sell-out history is N/A.
