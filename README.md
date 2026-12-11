# DealDrop

DealDrop is a single-company flash-deal reservation platform. Staff schedule limited-stock deals, and customers reserve units for a fixed duration and complete simulated payments. The planned monorepo uses a modular monolith with Clean Architecture principles.

## Technology stack

| Area | Technology |
| --- | --- |
| Backend | ASP.NET Core (.NET 10) |
| Frontend | Angular 21, Angular Material 21, TypeScript, SCSS |
| Database | PostgreSQL |
| Supporting infrastructure | Redis and Docker Compose |
| Repository | Monorepo |
| Architecture | Modular Monolith with Clean Architecture |

## Development status

The backend includes API, Worker and PaymentMock hosts with separate PostgreSQL migration histories. It supports reservations, payments, orders, payment reconciliation and exclusive FIFO waitlist offers. Angular provides public deal browsing, customer reservations and waitlists, checkout and order history, and staff deal management, reconciliation and analytics. Docker Compose brings up the application hosts and supporting services for local development.

## Run the development stack

### Localhost HTTPS certificate

From the repository root, use your regular development account to trust and export the same .NET development certificate in one command. Accept the account's trust prompt if one appears.

```powershell
$tlsDirectory = (New-Item -ItemType Directory -Path .tmp/dealdrop-https -Force).FullName
dotnet dev-certs https --trust --format PEM --no-password --export-path (Join-Path $tlsDirectory 'localhost.pem')
dotnet dev-certs https --check --trust
```

The PEM export writes `localhost.pem` and its matching `localhost.key` to `.tmp/dealdrop-https`. Keep the private key in this Git-ignored directory and use it only for local development. Open the site by its certificate name, `localhost`. After renewing the certificate, restart hybrid mode or recreate the Docker frontend with `docker compose up -d --no-build --no-deps --force-recreate --wait frontend`. Keep TLS verification enabled.

### Local database credentials

Start Docker Desktop with Linux containers enabled. From the repository root, copy `.env.example` to `.env` if needed, then set five distinct local passwords for the PostgreSQL bootstrap administrator and the runtime and migration accounts for each database. Create the Redis password file once. Git ignores both local files.

```powershell
if (!(Test-Path .env)) { Copy-Item .env.example .env }
# Set the passwords in .env before proceeding.
if (!(Test-Path .env.redis)) {
    $bytes = New-Object byte[] 32
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($bytes) } finally { $random.Dispose() }
    $password = [BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $PWD '.env.redis'), $password)
    Remove-Variable password
}
```

### Hybrid development

Use .NET SDK 10.0.401 or a later patch in the same feature band and Node.js 24 LTS. After setting up the localhost certificate and credentials above, install Angular dependencies once. Apply [both database migrations](#work-with-database-migrations) if this is a fresh PostgreSQL volume or the schema is out of date.

```powershell
npm --prefix frontend/dealdrop-web ci
.\start-dev.ps1
```

Open `https://localhost:4200`. Angular reloads frontend edits and proxies relative `/api/v1` requests to `https://localhost:7080` using the exported certificate. This preserves Secure cookies and same-origin CSRF protection. The local Worker and PaymentMock use the same PostgreSQL databases and runtime credentials as Compose. PaymentMock binds to `http://127.0.0.1:5081`. PostgreSQL and password-protected Redis run in Docker on `127.0.0.1`, with host ports `5433` and `6379` by default. Override them in `.env` with `POSTGRES_HOST_PORT` and `REDIS_HOST_PORT`. Redis credentials come from `.env.redis`.

Startup stops the containerized application services and builds the .NET hosts locally. Run `.\stop-dev.ps1` to stop the script-managed processes and backing containers while keeping data volumes. Use the same stop and start commands after .NET changes. Logs are in `.tmp/dealdrop-dev`. Stop hybrid mode before starting the full Docker stack.

Angular reloads frontend edits during Hybrid development. After adding API routes or changing .NET code, stop and start Hybrid mode to load the current backend build. If analytics reports that the running API lacks its endpoints, check for `/api/v1/staff/analytics/overview` and `/api/v1/staff/deals/{id}/analytics` in `https://localhost:7080/openapi/v1.json`.

In the staff area, open a deal or its stock ledger and select **Reconcile inventory**. Admins can reconcile any deal. Deal Managers can reconcile their own deals. **Run reconciliation** refreshes the read-only report. If a discrepancy appears, record the deal and report timestamp, review the ledger and reservation history, and check the API log for the failed checks. [Reconciliation API and result fields](docs/api-design.md#inventory-reconciliation)

Open the staff **Dashboard** for analytics, or select **Deal analytics** on a deal. The calendar includes both displayed dates in UTC. Inventory, deal status, and pending payments describe current state, while the date range filters activity metrics. Waitlist claim conversion measures the share of offers issued during the selected dates that led to a reservation. [Analytics metric definitions](docs/business-rules.md#staff-analytics)

### Mock payments

Before testing payments, set `PAYMENT_MOCK_SERVICE_KEY` in the Git-ignored `.env` to a unique random 32-byte hexadecimal secret. Use the same generation approach as for the Redis password. Both startup modes pass this key to the API, Worker, and PaymentMock. The mock binds to loopback in hybrid mode and stays on the private backend network in the full stack. Optional delay, load-testing and reconciliation settings are listed in `.env.example`. The payment API accepts only the [documented test cards](docs/api-design.md#paymentmock-endpoints).

### Worker recovery

The four jobs poll independently. Configure lifecycle and expiration with the `DEAL_LIFECYCLE_*` and `RESERVATION_EXPIRATION_*` settings in `.env.example`. The `PAYMENT_RECONCILIATION_*` settings control payment reconciliation. The `WAITLIST_*` settings configure exclusive offer duration, poll interval and batch size. After a restart, overdue work is rediscovered from PostgreSQL. Pending payment attempts wait for their persisted next reconciliation time.

For a stalled job, check `.tmp/dealdrop-dev/worker.log` and `worker.error.log` in hybrid mode or run `docker compose logs --tail 100 worker`. Look for the job name, retry delay, recovery batch, and any overdue payment ID. Check PostgreSQL connectivity for poll failures and PaymentMock health and the shared key configuration for unresolved payments. The Worker health probe checks liveness. Use the logs to verify progress. The local stop script forcibly terminates processes. Compose allows a graceful stop.

For an inventory invariant or database constraint failure, compare inventory and ledger totals in a single consistent database snapshot and inspect the related reservation history. Pending payment stock stays held until a definitive provider outcome. See the [transaction and recovery rules](docs/business-rules.md#transactions-and-recovery).

### Full Docker Compose startup

With the same certificate and credentials, run the base Compose configuration.

```powershell
docker compose config --quiet
docker compose --parallel 1 build
docker compose up -d --wait
docker compose ps
```

If the images are already built and the image inputs have not changed, use `docker compose up -d --no-build --wait` to apply Compose-only changes.

Open `https://localhost:8080` for Angular. Nginx terminates TLS with the mounted localhost certificate, serves SPA routes, and forwards same-origin `/api/v1` requests to the private API address. The application health checks report process availability. PostgreSQL and Redis have their own service probes.

For a command-line client that uses a separate trust store, pass the public PEM explicitly. For example, run `curl.exe --fail --cacert .tmp/dealdrop-https/localhost.pem https://localhost:8080/health` from the repository root.

The six containers have a combined runtime memory limit of 1,440 MiB. The serial build command above limits build concurrency on smaller Docker Desktop VMs.

Connect to PostgreSQL from the host on `127.0.0.1:5433` using the credentials for either `dealdrop_db` or `payment_mock_db`. Inside Compose, PostgreSQL listens on `postgres:5432`. The host bindings default to loopback and can be changed with `FRONTEND_PORT` and `POSTGRES_HOST_PORT` in `.env`. Nginx connects to the API over the web network. PostgreSQL, Redis, and PaymentMock stay on the backend network.

In the full Docker stack, Redis requires a password and has no published host port. Compose mounts `.env.redis` as a file secret for Redis, API, and Worker. Redis derives its ACL on tmpfs and denies administrative and dangerous commands. The API and Worker receive the secret path for future Redis client integration.

The PostgreSQL bootstrap script provisions databases and login roles on first initialization of the data volume. Run schema migrations as the corresponding migration account. API, Worker, and PaymentMock receive runtime credentials. Migrations grant the runtime account only the object permissions each feature needs. Stock ledger access is limited to `SELECT` and `INSERT`.

For a volume initialized with an earlier bootstrap, apply the new role grants and transfer existing application object ownership to the migration role as a database administrator before switching credentials. Changing `.env` alone does not update existing PostgreSQL roles. `docker compose down` preserves the PostgreSQL and Redis volumes.

Nginx replaces incoming forwarded IP and scheme headers with the values from its own connection. The API trusts a single hop from Nginx's static address, `10.210.52.2`, on the isolated web network. Docker assigns dynamic addresses from `10.210.52.8/29` within the `10.210.52.0/28` subnet, leaving the Nginx address available even when the API starts first. The defaults require no environment overrides. If the subnet conflicts with another network, set `FRONTEND_WEB_SUBNET`, `FRONTEND_WEB_DYNAMIC_RANGE`, and `FRONTEND_PROXY_IP` together in `.env`. Choose an unused subnet, a dynamic range contained in it, and an unused proxy address inside the subnet and outside that range. The `api-protection-keys` volume keeps antiforgery Data Protection keys across container restarts. Use a deployment certificate and protect the key store outside local development.

## Work with database migrations

The persistence projects use EF Core, EF Core Design, and the local `dotnet-ef` tool at 10.0.15, with Npgsql EF Core provider 10.0.4 targeting PostgreSQL 17. Infrastructure uses ASP.NET Core Identity EF Core 10.0.15. From the repository root, restore the tool and start the backing services.

```powershell
dotnet tool restore
docker compose up -d --wait postgres redis
New-Item -ItemType Directory -Path .tmp -Force | Out-Null
```

Set migration credentials in the current PowerShell session. Use the database's runtime **username** as the grant recipient, its separate migration username and password for the connection, and the host port from `.env` (5433 by default). The .NET hosts and tools read process environment variables. Compose reads `.env` when it launches containers.

```powershell
$env:Postgres__Host = '127.0.0.1'
$env:Postgres__Port = '5433'
$env:Postgres__Database = 'dealdrop_db'
$env:Postgres__Username = Read-Host 'DealDrop runtime username'
$env:Postgres__MigrationUsername = Read-Host 'DealDrop migration username'
$env:Postgres__MigrationPassword = [Net.NetworkCredential]::new(
    '', (Read-Host 'DealDrop migration password' -AsSecureString)).Password

dotnet ef migrations script --project src/DealDrop.Infrastructure --startup-project src/DealDrop.Infrastructure --context DealDropDbContext --output .tmp/dealdrop-schema.sql
# Inspect the script and confirm the target database before applying.
dotnet ef database update --project src/DealDrop.Infrastructure --startup-project src/DealDrop.Infrastructure --context DealDropDbContext
Remove-Item Env:Postgres__MigrationPassword
```

For `payment_mock_db`, set the PaymentMock runtime username and migration credentials. Use `src/DealDrop.PaymentMock` as both project arguments and `PaymentMockDbContext` as the context. Keep the two migration histories separate. For a new migration, use the same project and context arguments with `dotnet ef migrations add <Name> --output-dir Persistence/Migrations`. Include explicit runtime grants for new objects in the migration and inspect the generated SQL before applying it. The hosts use scoped runtime contexts and schema changes run through the CLI.

Run the database test projects sequentially on Docker Desktop. They use Testcontainers.PostgreSql 4.17.0 to provision isolated PostgreSQL 17 containers with separate test credentials.

```powershell
dotnet test tests/DealDrop.IntegrationTests
dotnet test tests/DealDrop.PaymentMock.Tests
```

## Build the backend

Install .NET SDK 10.0.401 or a later patch in the same feature band. Run these commands from the repository root.

```powershell
dotnet restore DealDrop.slnx
dotnet build DealDrop.slnx --no-restore
```

API and PaymentMock serve `GET /health` and expose the OpenAPI document at `/openapi/v1.json` in Development. Health reflects process availability only.

## Build and test the frontend

From `frontend/dealdrop-web`, run `npm run build` for a production build or `npm test -- --watch=false` for the Angular tests.

## Manage reservations

Sign in as a Customer and open a live deal. Choose a quantity and select **Reserve now**. **My Reservations** shows the hold, its price and expiry, and its event history. You can cancel an eligible hold from its detail page. The countdown uses server time when available and refreshes the reservation at the deadline. The API and Worker determine when inventory becomes available again.

If a reservation response is interrupted, select **Retry reservation** to submit the same quantity with the original idempotency key. The pending request stays in memory while the tab stays open. After a full reload, check **My Reservations** before making a new request.

Under **Staff → Reservations**, Admins can view all holds and Deal Managers can view reservations for their own deals. Both lists use the API's pagination. Staff reservation pages are read-only.

## Test the waitlist in the browser

Apply the DealDrop migration before starting the updated API and Worker. Use a test deal and separate browser profiles for the three Customer sessions and Admin so that they keep separate session cookies.

1. Start with one available unit on a published deal that will stay open during testing. As the first Customer, reserve that unit to sell out the deal.
2. In two other Customer sessions, open the sold-out deal and select **Join waitlist** in order. Check **My waitlist** for the two positions.
3. As the first Customer, cancel the hold. Check that the second Customer sees an offer indicator and a countdown in **My waitlist**, while the third remains queued. Try to reserve the unit in the first session and confirm the held offer remains exclusive.
4. Use **Decline offer**, or wait for the Worker to expire the offer. Check that the third Customer receives it. Select **Claim offer** and confirm the checkout flow shows one held unit with the normal reservation duration.
5. As Admin, open the deal's **Waitlist** and **Deal analytics** views. Compare the status history, issuance counts, and claim conversion. Run inventory reconciliation during the offer and after claim. In a Deal Manager session, verify access to that manager's own deal waitlist.

The default offer window is 300 seconds. In local `.env`, set `WAITLIST_OFFER_DURATION_SECONDS` (1–3,600) to a shorter value for expiry testing through Compose or Hybrid. The Worker defaults to `WAITLIST_POLL_SECONDS=5` (1–300) and `WAITLIST_BATCH_SIZE=100` (1–1,000). Directly launched hosts use `Waitlist__OfferDurationSeconds`, `Waitlist__PollSeconds`, and `Waitlist__BatchSize`. Keep the offer duration consistent across API and Worker. [Waitlist API and replay behavior](docs/api-design.md#waitlist-management)

## Checkout and orders

Open an eligible hold under **My reservations** and select **Proceed to Checkout**. The checkout summary uses the reserved quantity and unit price. Choose one of the mock card shortcuts and select **Pay now**. After approval, **View order** opens the confirmation. **My orders** lists previous orders, and the reservation detail shows payment attempts.

A decline preserves the original hold deadline. A timeout leaves the payment pending, and the page checks its status until the Worker resolves it. Refreshing checkout restores the current server state. If a request was interrupted before its outcome could be confirmed, checkout can resend the same request using its key and mock scenario saved in the same browser tab. The card field is cleared on submission, and browser storage holds only the recovery metadata.

## Documentation

- [Requirements and acceptance criteria](docs/requirements.md)
- [Architecture and recovery workflows](docs/architecture.md)
- [Logical database design](docs/database-design.md)
- [REST API design](docs/api-design.md)
- [Business rules and state machines](docs/business-rules.md)
- [Assignment design summary](docs/design-document.md)
- [Four-day implementation plan](docs/implementation-plan.md)
- [Contributor instructions](AGENTS.md) and [AI usage log](AI_USAGE.md)

## Provision demo accounts and deals

Apply the DealDrop migrations first. For this standalone command, set the PostgreSQL host, port and database as in the migration instructions. Set `Postgres__Username` and `Postgres__Password` to the DealDrop runtime credentials from `.env`, using a secure prompt for the password. From the repository root, enter four development-only passphrases of 15 to 128 characters. Use a distinct passphrase for each reviewer role and one shared passphrase for the 50 load-test customers.

```powershell
foreach ($name in 'AdminPassword', 'ManagerPassword', 'ReviewerPassword', 'TestCustomerPassword') {
    $value = [Net.NetworkCredential]::new('', (Read-Host $name -AsSecureString)).Password
    Set-Item -LiteralPath "Env:DemoAccounts__$name" -Value $value
    Remove-Variable value
}
try {
    dotnet run --project src/DealDrop.Api --no-build -- --environment Development --seed-demo-accounts
} finally {
    foreach ($name in 'AdminPassword', 'ManagerPassword', 'ReviewerPassword', 'TestCustomerPassword') {
        Remove-Item -LiteralPath "Env:DemoAccounts__$name"
    }
}
```

On a fresh database, the command creates `admin@dealdrop.test`, `manager@dealdrop.test`, `reviewer@dealdrop.test`, and `customer01@dealdrop.test` through `customer50@dealdrop.test`. Run it before opening the demo to reviewers. Repeat runs preserve existing credentials and fail if a seed email has a different role. Share reviewer passwords through a private channel. Sign in at `/login` on the active frontend. Public registration at `/register` creates a Customer account and then returns to login. See the [API authentication flow](docs/api-design.md#browser-authentication).

The same command creates three deals owned by the reviewer Deal Manager. They start in Scheduled, Live, and SoldOut states with matching initial inventory and ledger entries. A repeat run preserves existing deal state, dates, and balances. The Worker continues to advance their lifecycle on the normal schedule.

## Browse and manage deals

Open `/deals` to browse upcoming and live offers. The public detail shows the current status, stock, local dates, and a countdown. The page refreshes from the API during browsing and near the start or end deadline.

Sign in as Admin or a Deal Manager and open `/staff/deals`. Create an offer, edit it while it is a Draft, then confirm its schedule. The form displays your local time zone and sends UTC timestamps. Open a deal to see its inventory and paginated stock ledger. Admins can enter signed stock changes with a reason. The backend applies ownership and lifecycle rules to every request. Deal lists and ledgers use server-side pagination. Search and filters are unavailable in the current API.
