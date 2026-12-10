using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DealDrop.PaymentMock.Persistence;

internal static class PaymentMockPostgres
{
    internal static void Configure(
        DbContextOptionsBuilder options,
        IConfiguration configuration,
        bool useMigrationRole = false)
    {
        var postgres = configuration.GetSection("Postgres");
        var database = Require(postgres, "Database");
        if (database != "payment_mock_db")
        {
            throw new InvalidOperationException("PaymentMock requires Postgres:Database to be payment_mock_db.");
        }

        var connectionString = new NpgsqlConnectionStringBuilder
        {
            Host = Require(postgres, "Host"),
            Port = postgres.GetValue<int?>("Port") ?? 5433,
            Database = database,
            Username = Require(postgres, useMigrationRole ? "MigrationUsername" : "Username"),
            Password = Require(postgres, useMigrationRole ? "MigrationPassword" : "Password")
        };

        if (useMigrationRole)
        {
            var runtimeRole = Require(postgres, "Username");
            if (connectionString.Username == runtimeRole)
            {
                throw new InvalidOperationException("Use distinct PaymentMock migration and runtime account names.");
            }

            connectionString.Options = $"-c dealdrop.runtime_role={EscapeStartupOption(runtimeRole)}";
        }

        options.UseNpgsql(connectionString.ConnectionString, npgsql => npgsql
            .SetPostgresVersion(17, 0)
            .MigrationsHistoryTable("__ef_migrations_history", "public"));
    }

    private static string Require(IConfigurationSection postgres, string key)
    {
        var value = postgres[key];
        return !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"Set the Postgres:{key} configuration value.");
    }

    private static string EscapeStartupOption(string value)
    {
        var escaped = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (character == '\\' || char.IsWhiteSpace(character))
            {
                escaped.Append('\\');
            }

            escaped.Append(character);
        }

        return escaped.ToString();
    }
}
