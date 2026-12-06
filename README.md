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

The backend includes API, Worker and PaymentMock hosts, a domain model, and PostgreSQL persistence with separate initial migrations. Angular provides customer and staff layouts with placeholder routes. Docker Compose brings up the application hosts and supporting services for local development. Business endpoints and authentication behavior are pending.

## Run the development stack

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
docker compose config --quiet
docker compose --parallel 1 build
docker compose up -d --wait
docker compose ps
```

Open `http://localhost:8080` for Angular. Nginx serves SPA routes and forwards same-origin `/api/v1` requests to the API. The application health checks report process availability. PostgreSQL and Redis have their own service probes. Business endpoints will be added in later milestones.

The six containers have a combined runtime memory limit of 1,440 MiB. The serial build command above limits build concurrency on smaller Docker Desktop VMs.

Connect to PostgreSQL from the host on `127.0.0.1:5433` using the credentials for either `dealdrop_db` or `payment_mock_db`. Inside Compose, PostgreSQL listens on `postgres:5432`. The host bindings default to loopback and can be changed with `FRONTEND_PORT` and `POSTGRES_HOST_PORT` in `.env`. Nginx connects to the API over the web network. PostgreSQL, Redis, and PaymentMock stay on the backend network.

Redis requires a password and has no published host port. Compose mounts `.env.redis` as a file secret for Redis, API, and Worker. Redis derives its ACL on tmpfs and denies administrative and dangerous commands. The API and Worker receive the secret path for future Redis client integration.

The PostgreSQL bootstrap script provisions databases and login roles on first initialization of the data volume. Run schema migrations as the corresponding migration account. API, Worker, and PaymentMock receive runtime credentials. Migrations grant the runtime account only the object permissions each feature needs. Stock ledger access is limited to `SELECT` and `INSERT`.

For a volume initialized with an earlier bootstrap, apply the new role grants and transfer existing application object ownership to the migration role as a database administrator before switching credentials. Changing `.env` alone does not update existing PostgreSQL roles. `docker compose down` preserves the PostgreSQL and Redis volumes.

The development stack serves HTTP on loopback. Use HTTPS for deployments and for local secure-cookie testing once certificate configuration is agreed.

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

For a locally launched API, Worker or PaymentMock, set the same host, port and database variables. Set `Postgres__Username` and `Postgres__Password` to that service's runtime credentials, using the secure prompt above for the password. Keep these variables in the process environment and close the session or clear the password when finished.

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

To check the local hosts, run each command in a separate PowerShell terminal.

```powershell
dotnet run --project src/DealDrop.Api --no-build -- --urls http://localhost:5080 --environment Development
dotnet run --project src/DealDrop.PaymentMock --no-build -- --urls http://localhost:5081 --environment Development
```

Both hosts serve `GET /health` and expose the OpenAPI document at `/openapi/v1.json` in Development. Health reflects process availability only.

## Run the frontend

Use Node.js 24 LTS. From the repository root, run the following in PowerShell.

```powershell
cd frontend/dealdrop-web
npm ci
npm start
```

Open `http://localhost:4200` for the customer area or `http://localhost:4200/staff` for the staff area. In a separate terminal, start the main API with the command above when testing the proxy. The Angular development server forwards relative `/api/v1` requests to `http://localhost:5080`.

From `frontend/dealdrop-web`, run `npm run build` for a production build or `npm test -- --watch=false` for the foundation tests.

When authentication is implemented, serve the app and API through the same HTTPS origin. The API will issue Secure, HttpOnly, SameSite session cookies, and the client and API must agree on antiforgery token delivery and validation for mutations. The API enforces authorization. Browser storage must remain free of authentication credentials.

## Documentation

- [Requirements and acceptance criteria](docs/requirements.md)
- [Architecture and recovery workflows](docs/architecture.md)
- [Logical database design](docs/database-design.md)
- [REST API design](docs/api-design.md)
- [Business rules and state machines](docs/business-rules.md)
- [Assignment design summary](docs/design-document.md)
- [Four-day implementation plan](docs/implementation-plan.md)
- [Contributor instructions](AGENTS.md) and [AI usage log](AI_USAGE.md)
