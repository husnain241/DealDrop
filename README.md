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

The backend includes API, Worker and PaymentMock hosts alongside the domain model and its unit tests. Angular provides customer and staff layouts with placeholder routes. Docker Compose brings up the application hosts and their supporting services for local development. Business endpoints and database migrations are pending.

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
