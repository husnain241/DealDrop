using DealDrop.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

namespace DealDrop.IntegrationTests;

public sealed class PostgreSqlFixture : IAsyncLifetime
{
    private const string Database = "dealdrop_db";
    private const string MigrationRole = "dealdrop_test_migrator";
    private const string RuntimeRole = "dealdrop_test_runtime";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase(Database)
        .WithUsername("dealdrop_test_bootstrap")
        .WithPassword(Guid.NewGuid().ToString("N"))
        .Build();

    private readonly string _migrationPassword = Guid.NewGuid().ToString("N");
    private readonly string _runtimePassword = Guid.NewGuid().ToString("N");

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var bootstrap = new NpgsqlConnection(_container.GetConnectionString());
        await bootstrap.OpenAsync();
        await CreateRoleAsync(bootstrap, MigrationRole, _migrationPassword);
        await CreateRoleAsync(bootstrap, RuntimeRole, _runtimePassword);

        await using var grants = new NpgsqlCommand(
            """
            REVOKE ALL ON DATABASE dealdrop_db FROM PUBLIC;
            GRANT CONNECT ON DATABASE dealdrop_db TO dealdrop_test_migrator, dealdrop_test_runtime;
            REVOKE ALL ON SCHEMA public FROM PUBLIC;
            GRANT USAGE, CREATE ON SCHEMA public TO dealdrop_test_migrator;
            GRANT USAGE ON SCHEMA public TO dealdrop_test_runtime;
            """, bootstrap);
        await grants.ExecuteNonQueryAsync();

        await using var database = CreateMigrationContext();
        Assert.Empty(await database.Database.GetAppliedMigrationsAsync());
        await database.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    internal DealDropDbContext CreateMigrationContext() =>
        CreateContext(MigrationRole, _migrationPassword, $"-c dealdrop.runtime_role={RuntimeRole}");

    internal DealDropDbContext CreateRuntimeContext() => CreateContext(RuntimeRole, _runtimePassword);

    internal IReadOnlyDictionary<string, string?> CreateRuntimeSettings()
    {
        var connection = new NpgsqlConnectionStringBuilder(_container.GetConnectionString());
        return new Dictionary<string, string?>
        {
            ["Postgres:Host"] = connection.Host,
            ["Postgres:Port"] = connection.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Postgres:Database"] = Database,
            ["Postgres:Username"] = RuntimeRole,
            ["Postgres:Password"] = _runtimePassword
        };
    }

    internal async Task ResetAccountsAsync()
    {
        await using var database = CreateMigrationContext();
        await database.Database.ExecuteSqlRawAsync("TRUNCATE TABLE public.users, public.roles CASCADE");
    }

    private DealDropDbContext CreateContext(string role, string password, string? connectionOptions = null)
    {
        var connection = new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
        {
            Username = role,
            Password = password,
            Pooling = false
        };
        if (connectionOptions is not null)
        {
            connection.Options = connectionOptions;
        }

        var options = new DbContextOptionsBuilder<DealDropDbContext>()
            .UseNpgsql(connection.ConnectionString, postgres => postgres
                .SetPostgresVersion(17, 0)
                .MigrationsHistoryTable("__ef_migrations_history", "public"))
            .Options;
        return new DealDropDbContext(options);
    }

    private static async Task CreateRoleAsync(NpgsqlConnection connection, string role, string password)
    {
        // PostgreSQL utility statements require literals. Format them using server-side identifier and literal quoting.
        await using var format = new NpgsqlCommand(
            "SELECT format('CREATE ROLE %I LOGIN PASSWORD %L', $1, $2)", connection);
        format.Parameters.Add(new NpgsqlParameter { Value = role });
        format.Parameters.Add(new NpgsqlParameter { Value = password });
        var createRoleSql = (string)(await format.ExecuteScalarAsync())!;

        await using var createRole = new NpgsqlCommand(createRoleSql, connection);
        await createRole.ExecuteNonQueryAsync();
    }
}
