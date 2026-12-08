using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using DealDrop.PaymentMock.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DealDrop.PaymentMock;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ChargeInput(Guid ReservationId, decimal Amount, string? Currency, string? Scenario, string? CardLastFour);
internal sealed record ChargeResult(Guid Id, string Status);

internal sealed class ChargeOptions
{
    public int ResponseDelayMilliseconds { get; set; }
    public int RandomDeclinePercent { get; set; }
    public int RandomTimeoutPercent { get; set; }
    public bool IsValid() => ResponseDelayMilliseconds is >= 0 and <= 60_000 &&
        RandomDeclinePercent is >= 0 and <= 100 && RandomTimeoutPercent is >= 0 and <= 100 &&
        RandomDeclinePercent + RandomTimeoutPercent <= 100;
}

internal static class Charges
{
    internal static void MapCharges(this WebApplication app)
    {
        var endpoints = app.MapGroup("/charges");
        endpoints.AddEndpointFilter(async (context, next) =>
        {
            var configuration = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
            var expected = configuration["PaymentMock:ServiceKey"];
            var supplied = context.HttpContext.Request.Headers["X-PaymentMock-Key"];
            return expected is { Length: >= 32 and <= 128 } && supplied.Count == 1 &&
                supplied[0] is { Length: >= 32 and <= 128 } key &&
                CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(expected)),
                    SHA256.HashData(Encoding.UTF8.GetBytes(key)))
                ? await next(context)
                : Results.Unauthorized();
        });
        endpoints.MapPost("", CreateAsync).WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(4096));
        endpoints.MapGet("/{idempotencyKey}", LookupAsync);
    }

    private static async Task<IResult> CreateAsync(HttpRequest request, ChargeInput input, PaymentMockDbContext database,
        IOptions<ChargeOptions> settings, CancellationToken cancellationToken)
    {
        var keys = request.Headers["Idempotency-Key"];
        if (keys.Count != 1 || !TryKey(keys[0], out var key) || !IsValid(input))
        {
            return Results.Problem(statusCode: 400, title: "Invalid mock charge parameters");
        }

        var material = string.Create(CultureInfo.InvariantCulture,
            $"charge-v1:{input.ReservationId:D}:{input.Amount:F2}:{input.Currency}:{input.Scenario}:{input.CardLastFour}");
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
        var options = settings.Value;
        var random = Random.Shared.Next(100);
        var randomize = input.Scenario == "Approved";
        var timedOut = input.Scenario == "Timeout" || (randomize && random < options.RandomTimeoutPercent);
        var declined = input.Scenario == "Declined" ||
            (randomize && !timedOut && random < options.RandomTimeoutPercent + options.RandomDeclinePercent);
        var outcome = declined ? "Declined" : "Approved";
        var delay = timedOut ? 15_000 : options.ResponseDelayMilliseconds;
        var scenario = randomize && timedOut ? "RandomTimeout" : randomize && declined ? "RandomDecline" : input.Scenario;

        // The insert commits before the response wait. A unique key fixes the outcome even across a restart.
        var inserted = await database.Database.ExecuteSqlAsync($"""
            WITH timing AS (SELECT clock_timestamp() AS now)
            INSERT INTO public.charges (id, idempotency_key, reservation_reference, amount, currency, status,
                card_last_four, scenario, resolved_outcome, request_fingerprint, created_at, resolve_at, completed_at)
            SELECT {Guid.NewGuid()}, {key}, {input.ReservationId}, {input.Amount}, {input.Currency},
                {(delay == 0 ? outcome : "Pending")}, {input.CardLastFour}, {scenario}, {outcome}, {fingerprint}, now,
                now + {delay} * interval '1 millisecond', CASE WHEN {delay} = 0 THEN now END
            FROM timing ON CONFLICT (idempotency_key) DO NOTHING
            """, cancellationToken);

        if (inserted == 1 && delay > 0)
        {
            await Task.Delay(delay, cancellationToken);
        }
        var charge = await ReadAsync(key, database, cancellationToken)
            ?? throw new InvalidOperationException("The mock charge was not persisted.");
        return charge.RequestFingerprint == fingerprint
            ? Results.Ok(new ChargeResult(charge.Id, charge.Status.ToString()))
            : Results.Problem(statusCode: 409, title: "The provider key belongs to a different charge");
    }

    private static async Task<IResult> LookupAsync(string idempotencyKey, PaymentMockDbContext database,
        CancellationToken cancellationToken)
    {
        if (!TryKey(idempotencyKey, out var key))
        {
            return Results.Problem(statusCode: 400, title: "Invalid provider key");
        }
        var charge = await ReadAsync(key, database, cancellationToken);
        return charge is null ? Results.NotFound() : Results.Ok(new ChargeResult(charge.Id, charge.Status.ToString()));
    }

    private static async Task<Charge?> ReadAsync(string key, PaymentMockDbContext database,
        CancellationToken cancellationToken)
    {
        await database.Database.ExecuteSqlAsync($"""
            UPDATE public.charges SET status = resolved_outcome, completed_at = resolve_at
            WHERE idempotency_key = {key} AND status = 'Pending' AND resolve_at <= clock_timestamp()
            """, cancellationToken);
        return await database.Charges.AsNoTracking().SingleOrDefaultAsync(charge => charge.IdempotencyKey == key, cancellationToken);
    }

    private static bool TryKey(string? value, out string key)
    {
        key = value ?? string.Empty;
        return Guid.TryParseExact(key, "N", out var id) && id != Guid.Empty && key == id.ToString("N");
    }

    private static bool IsValid(ChargeInput input) =>
        input.ReservationId != Guid.Empty && input.Amount is > 0 and <= 9_999_999_999_999_999.99m &&
        decimal.Round(input.Amount, 2) == input.Amount &&
        input.Currency is { Length: 3 } currency && currency.All(char.IsAsciiLetterUpper) &&
        (input.Scenario, input.CardLastFour) is ("Approved", "4242") or ("Declined", "0002") or ("Timeout", "0119");
}
