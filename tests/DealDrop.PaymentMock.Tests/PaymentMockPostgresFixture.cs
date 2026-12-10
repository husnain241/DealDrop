using DealDrop.PaymentMock.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace DealDrop.PaymentMock.Tests;

public sealed class PaymentMockPostgresFixture : IAsyncLifetime
{
    private const string RuntimeRole = "payment_mock_test_runtime";
    private const string MigrationRole = "payment_mock_test_migrator";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("payment_mock_db")
        .WithUsername("postgres")
        .WithPassword(Guid.NewGuid().ToString("N"))
        .WithCommand("-c", "shared_buffers=16MB", "-c", "max_connections=20")
        .Build();

    public string RuntimeConnectionString { get; private set; } = null!;
    public IReadOnlyList<string> AppliedMigrations { get; private set; } = [];

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        var runtimePassword = Guid.NewGuid().ToString("N");
        var migrationPassword = Guid.NewGuid().ToString("N");
        var bootstrapConnectionString = _postgres.GetConnectionString();

        await using (var bootstrap = new NpgsqlConnection(bootstrapConnectionString))
        {
            await bootstrap.OpenAsync();

            // The passwords are fixture-generated hexadecimal strings for this isolated container.
            await using var setup = new NpgsqlCommand($"""
                CREATE ROLE {RuntimeRole} LOGIN PASSWORD '{runtimePassword}';
                CREATE ROLE {MigrationRole} LOGIN PASSWORD '{migrationPassword}';
                REVOKE ALL ON DATABASE payment_mock_db FROM PUBLIC;
                GRANT CONNECT ON DATABASE payment_mock_db TO {RuntimeRole}, {MigrationRole};
                REVOKE ALL ON SCHEMA public FROM PUBLIC;
                GRANT USAGE ON SCHEMA public TO {RuntimeRole};
                GRANT USAGE, CREATE ON SCHEMA public TO {MigrationRole};
                """, bootstrap);
            await setup.ExecuteNonQueryAsync();
        }

        var migration = new NpgsqlConnectionStringBuilder(bootstrapConnectionString)
        {
            Username = MigrationRole,
            Password = migrationPassword,
            Options = $"-c dealdrop.runtime_role={RuntimeRole}"
        };
        await using var db = OpenDb(migration.ConnectionString);
        await db.Database.MigrateAsync();
        AppliedMigrations = (await db.Database.GetAppliedMigrationsAsync()).ToList();

        RuntimeConnectionString = new NpgsqlConnectionStringBuilder(bootstrapConnectionString)
        {
            Username = RuntimeRole,
            Password = runtimePassword
        }.ConnectionString;
    }

    public PaymentMockDbContext OpenRuntimeDb() => OpenDb(RuntimeConnectionString);

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    private static PaymentMockDbContext OpenDb(string connectionString)
    {
        var options = new DbContextOptionsBuilder<PaymentMockDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql
                .SetPostgresVersion(17, 0)
                .MigrationsHistoryTable("__ef_migrations_history", "public"))
            .Options;
        return new PaymentMockDbContext(options);
    }
}
