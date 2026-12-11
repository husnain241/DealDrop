# Software requirements

DealDrop serves one company. Staff publish limited-stock flash deals. Customers reserve quantities for fixed-duration holds and pay through a simulator. The delivery window is four working days.

## Must

| Area | Requirement and acceptance criteria |
| --- | --- |
| Authentication | Customers self-register and Admin creates staff accounts. ASP.NET Core Identity uses Argon2id password hashing. Login is rate limited. Authentication cookies use HttpOnly, Secure and SameSite. Protected requests check active account and session status. Logout revokes the current session and deactivation and role changes revoke affected sessions. State-changing requests have CSRF protection. |
| Deal management | Capture title, description, image, original and deal prices, total stock, go-live and end times, customer limit and hold duration. Enforce Draft, Scheduled, Live, SoldOut and Ended transitions. Activate and end scheduled deals automatically. Protect customer-sensitive properties after activation. |
| Reservations | Customers reserve one or more units. Stock and customer limits are enforced atomically. Held, PaymentPending and Confirmed quantities count toward the limit. Expiration and cancellation release stock exactly once. Reserve requests require idempotency keys and customers can read reservation history. |
| Payments | Use an independent mock with charge submission and lookup, deterministic approved, declined and 15-second timeout test cards, configurable delay and probabilistic outcomes for load testing. Accept only designated test card numbers. Pay requests require idempotency keys. Persist safe simulation parameters and at most the last four card digits. A timeout leaves payment pending and the Worker reconciles it. Preserve stock while payment can succeed. |
| Inventory | Maintain available, held and sold balances. Record initialization, reserve, cancel, expire, confirm and adjustments in an append-only ledger. Each stock mutation and ledger entry commit together. Reconciliation compares the current balances with the sum of ledger deltas from zero. |
| Runtime | Run frontend, API, Worker and PaymentMock as independent processes. Compose starts these services, PostgreSQL and Redis. Use health endpoints, structured logging, environment-based configuration and OpenAPI coverage for all endpoints. Keep secrets out of Git. |
| Seed data | Seed one reviewer account per role, 50 customer accounts, and scheduled, live and sold-out deals. |

### Roles and access

| Role | Allowed operations |
| --- | --- |
| Admin | Manage users, roles and account status. Access all deals and their reservations, waitlists, ledgers and analytics. |
| Deal Manager | Create deals and use permitted operations on owned deals and related data, including their waitlists. Editing is barred once a deal becomes live. |
| Customer | Browse deals. Reserve, pay, cancel and view their own reservations, and join, leave, view and claim their own waitlist entries subject to state and deadline rules. |

Staff cannot reserve or pay. Enforce role, ownership and resource state on the server. Return `403` for forbidden actions and `404` where resource existence must be concealed.

### Frontend

Use one Angular application with customer and staff areas. Customer screens cover login, registration, browse and deal details with go-live countdown, quantity selection, checkout with hold countdown, reservation list and history, and payment outcomes. Explain sold-out, limit, expiration and payment-failure outcomes. Staff screens cover dashboard, deal creation, editing and scheduling, reservation monitoring, stock ledger, reconciliation and Admin-only user management.

Use standalone components, feature-based organization, Angular Router, Reactive Forms, HttpClient, interceptors, guards, signals and RxJS where appropriate. Defer NgRx. Route guards support navigation and API policies enforce security.

### Quality and acceptance

Use xUnit, Testcontainers and WebApplicationFactory with real PostgreSQL for concurrency tests. Cover last-unit contention, concurrent customer limits, concurrent duplicate keys and mismatched payloads, expiry versus payment, duplicate expiry, cancel versus payment, duplicate payment submissions, provider approval before local confirmation, rollback on ledger failure, pending payment beyond expiry, duplicate finalization, authorization by role/owner/state, immediate session revocation, deal transitions and mock idempotency.

Include automated coverage for 1,000 customers competing for 50 units. Run the k6 scenario at that scale with double submissions, retries and support for random payment outcomes. Report successful reservations, rejections by reason, final stock, limit violations, duplicate allocations and charges, reconciliation discrepancies and response latency. Acceptance requires stock and ledger consistency, zero overselling, zero limit violations and zero duplicate allocations or charges. Performance targets are unspecified.

## Should

- FIFO waitlist for sold-out deals. Allocate one unit exclusively to each eligible Customer when stock becomes available. Use a configurable five-minute default window capped at deal end. Only the intended Customer can claim before the deadline. Leave, expiry and ineligibility release offers for the next Customer. Test claim, release and ordinary reservation together against PostgreSQL for FIFO and stock integrity.
- Real-time updates with SignalR or SSE.
- Staff analytics and date-range filtering, including waitlist entry and offer counts and offer-to-reservation conversion.
- In-app visibility for active offers, with a countdown and direct navigation to claim or decline.

## Could

- Virtual waiting room.
- Two API instances behind Nginx.
- Additional abuse protection.
- Mock payment webhook.

Complete the Must requirements before optional work.
