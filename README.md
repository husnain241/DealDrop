# DealDrop

DealDrop is a single-company flash-deal reservation platform. Staff schedule limited-stock deals, and customers reserve units for a fixed duration and complete simulated payments. The planned monorepo uses a modular monolith with Clean Architecture principles.

## Technology stack

| Area | Technology |
| --- | --- |
| Backend | ASP.NET Core (.NET 10) |
| Frontend | Angular |
| Database | PostgreSQL |
| Supporting infrastructure | Redis and Docker Compose |
| Repository | Monorepo |
| Architecture | Modular Monolith with Clean Architecture |

## Development status

The .NET 10 backend foundation includes an API, Worker, independent PaymentMock, three class libraries, and three xUnit test projects. The API and PaymentMock expose process-only health checks. Business features, automated tests, the Angular frontend, and Docker configuration are pending.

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

## Documentation

- [Requirements and acceptance criteria](docs/requirements.md)
- [Architecture and recovery workflows](docs/architecture.md)
- [Logical database design](docs/database-design.md)
- [REST API design](docs/api-design.md)
- [Business rules and state machines](docs/business-rules.md)
- [Assignment design summary](docs/design-document.md)
- [Four-day implementation plan](docs/implementation-plan.md)
- [Contributor instructions](AGENTS.md) and [AI usage log](AI_USAGE.md)
