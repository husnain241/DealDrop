# Architecture

DealDrop uses a modular monolith with Clean Architecture. The API and Worker are separate processes sharing use cases and invariants. The mock provider is an independent ASP.NET Core Minimal API with its own data.

```mermaid
flowchart LR
  Browser[Browser running Angular] --> Nginx[Nginx serving Angular assets]
  Nginx -->|Proxy API requests| API
  API --> MainDB[(dealdrop_db)]
  Worker --> MainDB
  API --> Redis
  Worker --> Redis
  API --> PaymentMock
  Worker --> PaymentMock
  PaymentMock --> MockDB[(payment_mock_db)]
```

```mermaid
flowchart TD
  API[DealDrop.Api] --> Application[DealDrop.Application]
  API --> Infrastructure[DealDrop.Infrastructure]
  Worker[DealDrop.Worker] --> Application
  Worker --> Infrastructure
  Infrastructure --> Application
  Infrastructure --> Domain[DealDrop.Domain]
  Application --> Domain
  PaymentMock[DealDrop.PaymentMock]
```

| Component | Responsibility |
| --- | --- |
| Domain | Entities, business rules, invariants and state transitions |
| Application | Use cases, DTOs, interfaces, validation and orchestration |
| Infrastructure | EF Core, Npgsql, PostgreSQL, Identity, sessions, Redis and provider HTTP integration |
| API | ASP.NET Core Web API controllers, authentication, authorization handlers, middleware and dependency injection |
| Worker | Deal scheduling, hold expiration, payment reconciliation and waitlist recovery via shared use cases |
| PaymentMock | Charge creation, replay, lookup and durable simulated outcomes |
| Angular | Angular 21 client-side application with Angular Material 21, TypeScript and SCSS. Node.js 24 LTS is recommended for development. |

Business modules are Identity and User Management, Deal Management, Reservation Management, Payment Management, Inventory and Stock Ledger, Waitlist Management, and Reporting and Reconciliation. Use .NET 10 and C#, FluentValidation or built-in validation, Serilog, OpenAPI and Swagger, xUnit, Testcontainers, WebApplicationFactory, k6, Git and GitHub. Choose compatible, supported dependency versions during implementation.

## Reservation and payment

Reservation claims an idempotency key, locks the deal, validates the live period, stock and customer allocation, then persists the hold, inventory movement, history and response in one transaction.

```mermaid
sequenceDiagram
  participant C as Customer
  participant A as API
  participant D as DealDrop DB
  participant P as PaymentMock
  participant W as Worker
  C->>A: Pay with idempotency key
  A->>D: Transaction A claims eligible hold and persists attempt
  A->>P: Submit using persisted provider key
  alt Definitive response
    P-->>A: Approved or declined
    A->>D: Transaction B finalizes result
  else Timeout or crash
    W->>D: Read durable due attempts
    W->>P: Look up key and resubmit only if missing
    W->>D: Finalize definitive result or schedule retry
  end
```

The deal lock serializes stock writes for one deal and permits work on different deals concurrently. Keep lock durations short. Durable payment attempts make recovery possible after an HTTP timeout, process crash or lost local response. Pending attempts can keep stock held beyond the original deadline. Backoff and operational alerts address prolonged uncertainty. Redis supports auxiliary functions. PostgreSQL owns inventory correctness. Keep the design free of generic repositories, CQRS frameworks, MediatR, event sourcing, Kafka, Kubernetes and distributed inventory locks.

### Waitlist management

An entry retains the join, optional offer and terminal outcome in PostgreSQL. Available units transfer into held stock under the existing deal row lock. Reservation cancellation and expiry, definitive payment outcomes that release stock, and staff replenishment run queue promotion within their inventory transaction. A standard reservation also processes queued demand before allocating residual stock. The database provides the FIFO order and the time used to decide each transition.

A claim creates a Reservation and its initial history and links them to the entry. The claim ledger row records the ownership transfer. Stock was already moved at offer creation. Repeated claims return the associated reservation. After cancellation or a crash, the transaction either committed all changes or left the original state eligible for recovery.

An independent bounded Worker poll discovers due waitlist work and processes one deal transaction at a time. The deal row lock serializes the poll with HTTP mutations and other Worker instances. The batch size caps the number of synchronous queue transitions so a large release can require multiple polls. Any units remaining after a bounded pass stay protected from ordinary reservations while waiters remain. On restart the poll rediscovers queued entries, outstanding allocations and ended deals from PostgreSQL. The Angular customer layout polls the active offer count, and customers can check their queue position, open offers and history from the waitlist page. Staff read a scoped paginated view. [Waitlist business rules](business-rules.md#waitlist-and-exclusive-offers)

## Security and deployment

Use ASP.NET Core Identity with custom Argon2id hashing, opaque revocable session cookies and active-account checks on protected requests. Revoke sessions on logout, deactivation or role changes as applicable. Use HTTPS and same-origin Nginx routing where practical, with CSRF protection for mutations and centralized role, ownership and state policies. Parameterize SQL, expose DTOs, exclude credentials, tokens and full card data from logs, and protect internal payment endpoints. Use environment-based secrets and separate database credentials.

The local Compose stack defines `frontend`, `api`, `worker`, `payment-mock`, `postgres` and `redis`. PostgreSQL hosts two logical databases with separate runtime and migration roles. PostgreSQL and Redis use persistent volumes. Nginx and PostgreSQL publish loopback-only ports. Nginx proxies same-origin traffic across the web network to the API, which also joins the backend network. Compose checks all six services. The Worker probe confirms its process is running. See the [development stack instructions](../README.md#run-the-development-stack).

Redis requires authentication on the backend network. A file secret supplies the password, and the Redis ACL is generated on tmpfs. The API and Worker have the secret file available for future use.

Infrastructure owns the scoped `DealDropDbContext` used by the API and Worker. It maps Domain entities and the Identity, session, and idempotency persistence models. PaymentMock owns an independent scoped `PaymentMockDbContext` for charges. Both contexts use PostgreSQL 17 with their own migration histories and least-privilege runtime accounts. Apply schema changes explicitly with the corresponding migration login. See the [migration instructions](../README.md#work-with-database-migrations).

## Target repository layout

```text
AGENTS.md, README.md, AI_USAGE.md, .gitignore, .gitattributes, .editorconfig
DealDrop.slnx, Directory.Build.props, global.json
docs/
src/DealDrop.{Domain,Application,Infrastructure,Api,Worker,PaymentMock}/
frontend/dealdrop-web/
tests/DealDrop.{UnitTests,IntegrationTests,PaymentMock.Tests}/
scripts/load-tests/
docker/postgres/
docker/redis/
docker-compose.yml
.env.example
```

See the [implementation plan](implementation-plan.md#open-decisions) for unresolved design choices.

The Angular application uses standalone customer and staff layouts in `frontend/dealdrop-web/src/app/layouts`. Lazy feature routes live in `features`, and reusable presentation components live in `shared`. Angular HttpClient uses same-origin relative API paths under `/api/v1`. The development proxy targets the documented local API address.

The authentication feature keeps the current account DTO and session status in Angular signals. Startup and protected route navigation check `/auth/me`. Login and logout bootstrap antiforgery before submitting and refresh it after the identity changes. Angular adds the standard XSRF header to same-origin mutations. The browser manages the server session cookie, and client code stores no credentials or tokens. Route guards and navigation use the current role for UX. The API enforces authorization independently.

## Frontend design system

`src/_design-tokens.scss` defines the dark surface, brand and semantic colors, font stack, spacing, radii, elevation, motion, focus and breakpoints. `src/styles.scss` maps those tokens to Angular Material dark roles through `mat.theme`, `mat.theme-overrides` and public component overrides. Filled buttons use dark text on emerald. Product images use the existing URL validation and a local fallback.

The customer layout uses a sticky header on wider screens and wraps navigation on compact screens. The staff sidebar collapses to a disclosure on smaller screens. Feature pages share panel, notice, facts and action styles. Grids collapse as space narrows. Staff deals and stock ledger tables retain their column headings inside labeled, keyboard-scrollable regions.

Shared badges pair semantic colors with text. The inventory summary displays API balances and shows available, held and sold stock as proportions. The storefront skeleton uses static placeholders and a status message. Material menus and dialogs manage keyboard focus, and both shells provide a skip link. Prices, inventory and timers use tabular numerals. Countdown text stays outside live regions to avoid announcements every second. Reduced-motion preferences disable presentation transitions.

Catalog and staff deal filters operate on the current API page. Pagination, eligibility, countdown refresh, payment recovery and stock mutations use the existing API paths. The staff dashboard links to the available staff tools.

### Admin user management

The lazy Angular routes under `/staff/users` provide the account list, staff creation and account details. Each route requires the Admin role. The client uses the existing `/api/v1/users` endpoints with same-origin cookies and bootstraps CSRF before each mutation. The API enforces permissions and last-active-Admin protection. Role and status changes require confirmation, and details are fetched again after a successful change. A revoked administrator session returns to sign-in.

The API applies role and active-status filters and pagination. The name and email search narrows the currently loaded page. The account response provides name, email, role and active status along with its identifier. The list displays those fields and leaves out creation dates because the API does not return them.

## Account and session lifecycle

The API authenticates with a custom ASP.NET Core handler backed by a PostgreSQL session lookup. The Secure, HttpOnly, SameSite=Lax host-only cookie carries a fresh 256-bit opaque credential. PostgreSQL stores its SHA-256 digest. Each authenticated request checks the session, expiration, active account, and current role before constructing a principal. Sessions expire after eight hours by default, configurable via `Accounts__SessionHours`, with absolute expiry. Data Protection protects antiforgery tokens. Compose persists its keys in a dedicated volume, and the API accepts one hop of forwarded IP and scheme data from its configured Nginx address.

Identity handles user and role persistence. The hasher uses NSec Argon2id with 32 MiB of memory, two passes, parallelism one, and random 16-byte salts. The PHC string records parameters and supports upgrades when an older hash verifies. The password policy allows Unicode and spaces, requires 15 to 128 code points for new accounts, and rejects a small set of common passwords. Login and public registration share in-process client and identifier counters, each capped at 4,096 distinct keys per one-minute window. They also share a concurrency budget with staff creation. Use a shared limiter before deploying multiple API instances. Password reset, email verification, and MFA are outside this milestone.

Account creation and membership commit together. Administrative writes take a transaction-scoped PostgreSQL advisory lock before the target user row lock. Login locks the user row before checking current account state and creating a session. Role changes and deactivation revoke sessions in the same transaction. The first request after that transaction commits sees the revocation. Already-running requests can continue, so future critical business writes must revalidate access within their own transaction as needed.

The API requires authentication by default. Explicit public routes include registration, login, CSRF bootstrap, public deal browsing, health, and the development OpenAPI endpoint. Central policies enforce Admin, Staff, and Customer roles and the agreed ownership rules.

### Deal management and lifecycle

Deal management is shared between the API and Worker through Application contracts and the PostgreSQL implementation. Deal creation writes the Draft, inventory and initial ledger entry together. An existing deal writer takes its row lock first. Staff mutations then lock the actor's user and session rows in that order and recheck authorization, expiry and the deal deadline using PostgreSQL time. Stock adjustments commit the inventory, effective lifecycle change and append-only audit entry together.

The staff reconciliation page requests one PostgreSQL-backed report. Infrastructure reuses the staff deal ownership query and aggregates ledger deltas and reservation quantities in a single SELECT. Application evaluates the stock invariants on the returned snapshot. The API emits a structured warning for discrepancies with the deal ID, timestamp, and failed checks. The Angular page links from deal details and the stock ledger, displays exact counts, and requests a fresh snapshot on demand.

The Worker defaults to checking up to 100 due deals every five seconds. Each deal is processed in its own Read Committed transaction. A busy deal is skipped and can be picked up on a later poll. Public queries apply the same deadline rules using database time. Deal responses are marked `no-store` to keep caches from serving stale state. Transaction retries are limited to PostgreSQL deadlock or serialization failures that abort the transaction.

Deal lifecycle, reservation expiration, payment reconciliation and waitlist processing run independently. Each poll creates and disposes its own DI scope and waits for completion before scheduling the next poll. A failed poll adds exponential delay capped at the greater of 60 seconds and its configured interval. A successful poll restores the normal interval. Host shutdown cancels both waits and in-flight work. Compose gives the Worker 30 seconds to stop, and its health probe checks process liveness.

Angular deal routes call these endpoints through one typed service. Staff mutations bootstrap antiforgery through the existing auth service. The application uses backend paging and the current session role to display eligible actions. Public countdowns use the response `Date` header when available and re-query the API at lifecycle boundaries and at least every 30 seconds during active browsing. The API determines public visibility and valid transitions.

### Staff analytics

The staff analytics controller applies the existing staff policy. Application validates the filters, evaluates ratios, and handles out-of-scope selections. Infrastructure reuses the deal ownership rule and runs one parameterized PostgreSQL SELECT for a consistent snapshot. Reservations, payment attempts, orders and waitlist entries are aggregated independently before combining their counts. Waitlist outcomes use the offer issuance cohort. Analytics reads use existing runtime database privileges and acquire no row locks.

Angular shares the same analytics view between the staff dashboard and deal details. The Material date range maps calendar days to UTC bounds. Lightweight CSS charts pair with expandable data tables, and currency amounts keep their decimal-string precision in labels. [Analytics API contract](api-design.md#staff-analytics)
