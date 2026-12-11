# DealDrop design summary

DealDrop lets company staff schedule limited-stock deals and lets customers reserve units and pay through a simulator. The four-working-day MVP prioritizes inventory integrity, purchase limits, secure access and recovery.

```mermaid
flowchart LR
  UI[Angular via Nginx] --> API[ASP.NET Core API]
  API --> Core[Shared application and domain]
  Worker --> Core
  API --> Infra[Shared infrastructure]
  Worker --> Infra
  Infra --> DB[(PostgreSQL)]
  API --> Mock[PaymentMock]
  Worker --> Mock
  Mock --> MockDB[(Mock database)]
```

The modular monolith shares business logic between API and Worker. EF Core and Npgsql persist state. ASP.NET Core Identity uses Argon2id and revocable HTTPS cookies with CSRF protection. Server policies enforce role, ownership and resource state. Redis supports auxiliary functions.

**Data model.** A user has one role and can hold multiple sessions. Each deal has one inventory balance and many reservations, stock movements and waitlist entries. A waitlist entry can hold one exclusive offer and link to one claimed reservation. Reservations record quantity, price and deadline, and have status history, payment attempts and at most one order. Idempotency records bind callers and requests to recorded outcomes. The mock database stores independent charges keyed by provider idempotency key.

```mermaid
stateDiagram-v2
  [*] --> Draft
  Draft --> Scheduled
  Scheduled --> Live
  Scheduled --> SoldOut
  Live --> SoldOut
  SoldOut --> Live
  Scheduled --> Ended
  Live --> Ended
  SoldOut --> Ended
  Ended --> [*]
```

**API.** Under `/api/v1`, `/auth` handles sessions and registration, `/users` manages staff and roles, and `/deals` provides browsing, reservation creation and waitlist joins. `/reservations`, `/payments`, `/orders` and `/waitlist` expose customer state. `/staff/deals` and `/staff/reservations` serve staff operations and reporting. Each API exposes health, and PaymentMock supports POST `/charges` and GET `/charges/{idempotencyKey}`. See the [endpoint inventory](api-design.md).

**Concurrency.** A PostgreSQL deal row lock serializes allocation and stock changes per deal. Read Committed transactions validate available stock, outstanding offers and Held, PaymentPending and Confirmed reservations after locking, using the database clock. Newly released stock goes to the next eligible waiting Customers in order. Each stock mutation and corresponding ledger entry commit atomically. Reconciliation sums ledger deltas from zero and checks held stock against reservations and outstanding offers.

**Duplicate and expiry handling.** Reserve and Pay require user-scoped keys. A payment claim before expiry protects the hold and persists a provider key before the external call. The Worker recovers uncertain payments by looking up that key and safely resubmitting missing charges. Approval finalizes stock and creates one order. Decline restores the original hold if time remains or releases it once at expiry. Pending payments retain stock until a definitive outcome.

**Acceptance.** Verify the concurrency and authorization guarantees with real PostgreSQL and report the results of a k6 test with 1,000 customers competing for 50 units, including retries, duplicate submissions and reconciliation.
