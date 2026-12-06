using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace DealDrop.Infrastructure.Persistence;

public static class DealDropPersistence
{
    public static IServiceCollection AddDealDropPersistence(
        this IServiceCollection services,
        IConfiguration configuration) =>
        services.AddDbContext<DealDropDbContext>(
            options => Configure(options, key => configuration[key], useMigrationRole: false));

    internal static void Configure(
        DbContextOptionsBuilder options,
        Func<string, string?> getSetting,
        bool useMigrationRole)
    {
        var database = getSetting("Postgres:Database") ?? "dealdrop_db";
        if (!string.Equals(database, "dealdrop_db", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Configure the DealDrop context for dealdrop_db.");
        }

        var runtimeUser = Require(getSetting, "Postgres:Username");
        var connection = new NpgsqlConnectionStringBuilder
        {
            Host = getSetting("Postgres:Host") ?? "127.0.0.1",
            Port = int.Parse(getSetting("Postgres:Port") ?? "5433", CultureInfo.InvariantCulture),
            Database = database,
            Username = runtimeUser,
        };

        if (useMigrationRole)
        {
            connection.Username = Require(getSetting, "Postgres:MigrationUsername");
            connection.Password = Require(getSetting, "Postgres:MigrationPassword");
            if (string.Equals(connection.Username, runtimeUser, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Use separate DealDrop migration and runtime accounts.");
            }

            var escapedRole = string.Concat(runtimeUser.Select(character =>
                char.IsWhiteSpace(character) || character == '\\' ? $"\\{character}" : character.ToString()));
            connection.Options = $"-c dealdrop.runtime_role={escapedRole}";
        }
        else
        {
            connection.Password = Require(getSetting, "Postgres:Password");
        }

        options.UseNpgsql(connection.ConnectionString, postgres => postgres
            .SetPostgresVersion(17, 0)
            .MigrationsHistoryTable("__ef_migrations_history", "public"));
    }

    private static string Require(Func<string, string?> getSetting, string key) =>
        getSetting(key) is { } setting && !string.IsNullOrWhiteSpace(setting)
            ? setting
            : throw new InvalidOperationException($"Set {key} for DealDrop PostgreSQL.");
}
