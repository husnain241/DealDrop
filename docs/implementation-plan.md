# Four-day implementation plan

Deliver Must requirements first. Evaluate Should and Could work only after recording mandatory acceptance results. The milestones below are planned work.

Before Day 1, confirm a Docker-capable development or verification environment for PostgreSQL Testcontainers. Resolve the payment timing and replay contract before implementing checkout. Prepare the load-account provisioning strategy before the final acceptance run.

| Day | Ordered milestones | Acceptance |
| --- | --- | --- |
| 1 | Set dependency versions and project boundaries. Build schema and migrations, Identity, sessions, CSRF and server policies. Add health, logging and configuration foundations. Implement deal creation and scheduling rules. | Project references follow architecture. Real PostgreSQL migrations and initial seed run. Verify role, ownership and state policies, rate limiting and immediate revocation. Verify deal transitions. |
| 2 | Implement inventory ledger and reservation use cases, replay records, cancel and expiration, Worker scheduling, and reconciliation reporting. | PostgreSQL tests verify last-unit and customer-limit contention, duplicate keys, payload mismatch, duplicate expiry and rollback on ledger failure. Ledger totals equal current balances. |
| 3 | Implement PaymentMock and the two-transaction Pay flow, durable recovery, orders and payment queries. Connect customer and staff Angular flows as endpoints stabilize. | Verify test-card outcomes, provider idempotency, duplicate submissions and finalization, payment versus expiry and cancellation, pending stock protection, and recovery after approval before local commit. Verify customer and staff flows with role-appropriate access and clear error messages. |
| 4 | Finish staff and customer screens, OpenAPI, reviewer seed and deployment. Verify Compose with Nginx, HTTPS and health checks. Run automated suites and k6 and capture submission evidence. | Compose starts all six services. Verify one reviewer per role, 50 seeded customers and three required deal states. Capture 1,000-customer/50-unit results with rejection reasons, final stock, limit violations, duplicate allocations and charges, reconciliation and latency. Record executed checks and outstanding failures. |

## Open decisions

| Decision | Status |
| --- | --- |
| Frontend toolchain | Angular and Angular Material 21 are selected. Node.js 24 LTS is recommended. The frontend lockfile records the resolved dependencies. |
| Configured currency | Open. Sample API payloads use USD for illustration. |
| Local HTTPS certificate setup | Open. Secure cookie and same-origin flows require a working HTTPS setup. |
| Admin stock-adjustment boundaries | Task 5.10 allows Admin-only signed changes to total and available stock on Draft and unended published deals. |
| Manual deal ending | Open. The specified transitions describe scheduled ending. |
| Detailed session implementation | Task 5.9 uses opaque revocable cookies with an eight-hour absolute default. Bootstrap a fresh CSRF token before registration or login and after login or logout. |
| Reconciliation backoff and alert thresholds | Open. Five seconds is the proposed outbound API timeout. |
| Waitlist inventory design | Task 5.14.5 stores one exclusive unit per offer in held stock and transfers ownership on claim without changing balances. |
| Post-activation edits | Task 5.10 preserves Draft-only edits for both staff roles. Stock adjustments have their own rules. |
| Payment replay and timing | Confirm safe provider resubmission parameters, pending replay responses, randomized scenario precedence and how a claim validated before expiry but committed after it is handled. |
| Timeout simulation | Confirm the eventual outcome of the timeout test card and the charge status visible to lookup during the 15-second response delay. |
| Idempotency lifecycle | Task 5.11 resolves Reserve. Keys are bounded to 128 characters. Concurrent submissions wait for the first committed result. Rejected Reserve transactions roll back new claims. Retention and Pay-specific behavior remain open. |
| API access and reporting | Task 5.14.4 adds staff analytics with UTC date filtering and deal ownership scope. Task 5.14.5 adds waitlist entry and offer counts and offer claim conversion. |
| Deal editing and visibility | Task 5.10 limits editing and scheduling to Draft. Task 5.14.5 adds a public list option for unended SoldOut deals so Customers can join their waitlists. |
| Reviewer and load accounts | Task 5.9 seeds 53 accounts on a fresh development database. This includes three reviewer accounts and 50 additional Customers. Provisioning 1,000 distinct load accounts remains open. |

Docker Desktop and the local Compose configuration are available for the infrastructure milestone. Review the documentation and render the Mermaid diagrams before submission. Run the acceptance checks once their corresponding features exist.

Task 5.14.3 adds per-deal stock reconciliation with read-only PostgreSQL verification on disposable databases.

Task 5.14.4 adds on-demand overview and per-deal analytics. Verify formula and UTC boundary rules, authentication and ownership, current versus period results, chart data, and transaction consistency with PostgreSQL 17 and Hybrid HTTPS. [Staff analytics metrics](business-rules.md#staff-analytics)

Task 5.14.5 adds FIFO waitlist management, exclusive timed stock allocations, recovery, customer and staff views, and waitlist analytics. Verify the migration on an existing schema, lock and deadline behavior in PostgreSQL, and the join, promotion and checkout flow through Hybrid HTTPS. Task 5.14.6 follows with real-time delivery. [Waitlist lifecycle](business-rules.md#waitlist-and-exclusive-offers)

Task 5.10 adds deal endpoints, a shared PostgreSQL-backed lifecycle processor, administrative stock transactions, and idempotent development deal seeding. Reservation expiry, payment reconciliation, and Angular deal pages remain in their respective milestones.

Task 5.11 adds customer reservation and cancellation, scoped customer and staff reads, persisted Reserve replay, and expiration. The Worker defaults to five seconds and 100 records per poll. In Compose, set `RESERVATION_EXPIRATION_POLL_SECONDS` (1–300) and `RESERVATION_EXPIRATION_BATCH_SIZE` (1–1000) in `.env` to customize the defaults. For a directly launched Worker, use `ReservationExpiration__PollSeconds` and `ReservationExpiration__BatchSize`. Payment and Angular reservation flows remain deferred.
