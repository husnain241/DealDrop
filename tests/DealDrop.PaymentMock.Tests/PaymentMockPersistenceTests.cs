using DealDrop.PaymentMock.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace DealDrop.PaymentMock.Tests;

public sealed class PaymentMockPersistenceTests(PaymentMockPostgresFixture postgres)
    : IClassFixture<PaymentMockPostgresFixture>
{
    [Fact]
    public async Task MigrationCreatesIndependentChargeSchemaWithPendingResolutionIndex()
    {
        var migration = Assert.Single(postgres.AppliedMigrations);
        Assert.EndsWith("_InitialPaymentMockSchema", migration);

        await using var connection = new NpgsqlConnection(postgres.RuntimeConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT indexdef
            FROM pg_indexes
            WHERE schemaname = 'public'
              AND tablename = 'charges'
              AND indexname = 'ix_charges_pending_resolve_at';
            """, connection);
        var indexDefinition = Assert.IsType<string>(await command.ExecuteScalarAsync());
        Assert.Contains("(resolve_at) WHERE", indexDefinition);
        Assert.Contains("'Pending'", indexDefinition);

        command.CommandText = """
            SELECT count(*) FROM pg_constraint
            WHERE conrelid = 'public.charges'::regclass AND contype = 'f';
            """;
        Assert.Equal(0L, Assert.IsType<long>(await command.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task RuntimeRoundTripsChargeAndUpdatesStatus()
    {
        var charge = CreateCharge();
        var completedAt = charge.CreatedAt.AddSeconds(15);

        await using (var db = postgres.OpenRuntimeDb())
        {
            db.Charges.Add(charge);
            await db.SaveChangesAsync();
        }

        await using var readDb = postgres.OpenRuntimeDb();
        var stored = await readDb.Charges.AsNoTracking().SingleAsync(row => row.Id == charge.Id);
        Assert.Equal(charge.IdempotencyKey, stored.IdempotencyKey);
        Assert.Equal(charge.ReservationReference, stored.ReservationReference);
        Assert.Equal(charge.Amount, stored.Amount);
        Assert.Equal(charge.Currency, stored.Currency);
        Assert.Equal(charge.Status, stored.Status);
        Assert.Equal(charge.CardLastFour, stored.CardLastFour);
        Assert.Equal(charge.Scenario, stored.Scenario);
        Assert.Equal(charge.ResolvedOutcome, stored.ResolvedOutcome);
        Assert.Equal(charge.RequestFingerprint, stored.RequestFingerprint);
        Assert.Equal(charge.CreatedAt, stored.CreatedAt);
        Assert.Equal(TimeSpan.Zero, stored.CreatedAt.Offset);
        Assert.Equal(charge.ResolveAt, stored.ResolveAt);
        Assert.Null(stored.CompletedAt);

        var rowCount = await readDb.Charges.Where(row => row.Id == charge.Id).ExecuteUpdateAsync(update => update
            .SetProperty(row => row.Status, ChargeStatus.Approved)
            .SetProperty(row => row.CompletedAt, completedAt));
        Assert.Equal(1, rowCount);

        var completed = await readDb.Charges.AsNoTracking().SingleAsync(row => row.Id == charge.Id);
        Assert.Equal(ChargeStatus.Approved, completed.Status);
        Assert.Equal(completedAt, completed.CompletedAt);
    }

    [Fact]
    public async Task DuplicateProviderKeyIsRejectedForDifferentReservation()
    {
        var first = CreateCharge();
        var duplicate = CreateCharge(first.IdempotencyKey);
        await using var db = postgres.OpenRuntimeDb();
        db.Charges.Add(first);
        await db.SaveChangesAsync();
        db.Charges.Add(duplicate);

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var postgresError = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, postgresError.SqlState);
        Assert.Equal("ux_charges_idempotency_key", postgresError.ConstraintName);
    }

    [Theory]
    [InlineData("UPDATE public.charges SET amount = CAST(@value AS numeric) WHERE id = @id", "-1", "ck_charges_amount_positive")]
    [InlineData("UPDATE public.charges SET amount = CAST(@value AS numeric) WHERE id = @id", "NaN", "ck_charges_amount_positive")]
    [InlineData("UPDATE public.charges SET currency = @value WHERE id = @id", "usd", "ck_charges_currency")]
    [InlineData("UPDATE public.charges SET status = @value WHERE id = @id", "Expired", "ck_charges_status")]
    [InlineData("UPDATE public.charges SET resolved_outcome = @value WHERE id = @id", "Pending", "ck_charges_resolved_outcome")]
    [InlineData("UPDATE public.charges SET card_last_four = @value WHERE id = @id", "12X4", "ck_charges_card_last_four")]
    public async Task InvalidChargeValuesAreRejectedByPostgres(string update, string value, string constraintName)
    {
        var charge = CreateCharge();
        await using (var db = postgres.OpenRuntimeDb())
        {
            db.Charges.Add(charge);
            await db.SaveChangesAsync();
        }

        await using var connection = new NpgsqlConnection(postgres.RuntimeConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(update, connection);
        command.Parameters.AddWithValue("value", value);
        command.Parameters.AddWithValue("id", charge.Id);

        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal(constraintName, error.ConstraintName);
    }

    [Theory]
    [InlineData("CREATE TABLE public.runtime_probe (id integer)")]
    [InlineData("ALTER TABLE public.charges ADD COLUMN runtime_probe integer")]
    [InlineData("DROP TABLE public.charges")]
    [InlineData("DELETE FROM public.charges WHERE false")]
    [InlineData("DELETE FROM public.__ef_migrations_history WHERE false")]
    public async Task RuntimeCannotModifySchemaDeleteChargesOrChangeMigrationHistory(string sql)
    {
        await using var connection = new NpgsqlConnection(postgres.RuntimeConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand(sql, connection, transaction);

        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    private static Charge CreateCharge(string? idempotencyKey = null)
    {
        var createdAt = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);
        return new Charge
        {
            Id = Guid.NewGuid(),
            IdempotencyKey = idempotencyKey ?? Guid.NewGuid().ToString("N"),
            ReservationReference = Guid.NewGuid(),
            Amount = 15.25m,
            Currency = "USD",
            Status = ChargeStatus.Pending,
            CardLastFour = "0119",
            Scenario = "sample-delay",
            ResolvedOutcome = ChargeOutcome.Approved,
            RequestFingerprint = "sample-safe-fingerprint",
            CreatedAt = createdAt,
            ResolveAt = createdAt.AddSeconds(15)
        };
    }
}
