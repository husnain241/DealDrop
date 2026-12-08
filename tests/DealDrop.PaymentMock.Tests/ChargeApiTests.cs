using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using DealDrop.PaymentMock.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace DealDrop.PaymentMock.Tests;

public sealed class ChargeApiTests(PaymentMockPostgresFixture fixture) : IClassFixture<PaymentMockPostgresFixture>
{
    private static readonly string ServiceKey = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task ConcurrentDuplicatesAndPayloadConflictsKeepOneCharge()
    {
        using var host = new MockFactory(fixture);
        using var client = host.CreateClient();
        var reservation = Guid.NewGuid();
        var key = Guid.NewGuid().ToString("N");
        using var unauthorized = await client.GetAsync("/charges/" + key);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        client.DefaultRequestHeaders.Add("X-PaymentMock-Key", ServiceKey);
        using var missing = await client.GetAsync("/charges/" + key);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        using var invalid = await SendAsync(client, key, reservation, "Approved", "0002");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var replies = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => SendAsync(client, key, reservation, "Approved", "4242")));
        var results = new List<ChargeReply>();
        foreach (var reply in replies)
        {
            using (reply)
            {
                reply.EnsureSuccessStatusCode();
                results.Add((await reply.Content.ReadFromJsonAsync<ChargeReply>())!);
            }
        }
        var charge = Assert.Single(results.Distinct());
        Assert.Equal("Approved", charge.Status);
        using var conflict = await SendAsync(client, key, reservation, "Approved", "4242", amount: 21m);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        using var declined = await SendAsync(client, Guid.NewGuid().ToString("N"), Guid.NewGuid(), "Declined", "0002");
        Assert.Equal("Declined", (await declined.Content.ReadFromJsonAsync<ChargeReply>())!.Status);
        await using var db = fixture.OpenRuntimeDb();
        var row = await db.Charges.SingleAsync(item => item.IdempotencyKey == key);
        Assert.Equal((charge.Id, "4242", ChargeOutcome.Approved), (row.Id, row.CardLastFour, row.ResolvedOutcome));
        const string fullCardPattern = "4242424242424242|4000000000000002|4000000000000119";
        Assert.False(await db.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM public.charges c WHERE row_to_json(c)::text ~ {fullCardPattern}) AS "Value"
            """).SingleAsync());
    }

    [Fact]
    public async Task DelayedChargePersistsBeforeResponseAndResolvesAfterRestart()
    {
        var key = Guid.NewGuid().ToString("N");
        var reservation = Guid.NewGuid();
        Guid chargeId;
        using (var host = new MockFactory(fixture))
        using (var client = host.CreateClient())
        using (var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            client.DefaultRequestHeaders.Add("X-PaymentMock-Key", ServiceKey);
            var delayed = SendAsync(client, key, reservation, "Timeout", "0119", cancellationToken: cancellation.Token);
            await using var db = fixture.OpenRuntimeDb();
            Charge? row;
            do
            {
                row = await db.Charges.AsNoTracking().SingleOrDefaultAsync(item => item.IdempotencyKey == key, cancellation.Token);
                if (row is null)
                {
                    await Task.Delay(20, cancellation.Token);
                }
            } while (row is null);
            Assert.False(delayed.IsCompleted);
            Assert.Equal(ChargeStatus.Pending, row.Status);
            Assert.Equal(ChargeOutcome.Approved, row.ResolvedOutcome);
            Assert.Equal(TimeSpan.FromSeconds(15), row.ResolveAt - row.CreatedAt);
            chargeId = row.Id;
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await delayed);
        }

        using var restarted = new MockFactory(fixture, randomDeclinePercent: 100);
        using var restartedClient = restarted.CreateClient();
        restartedClient.DefaultRequestHeaders.Add("X-PaymentMock-Key", ServiceKey);
        using var pending = await restartedClient.GetAsync("/charges/" + key);
        Assert.Equal(new ChargeReply(chargeId, "Pending"), await pending.Content.ReadFromJsonAsync<ChargeReply>());
        await using var database = fixture.OpenRuntimeDb();
        await database.Database.ExecuteSqlAsync($"""
            UPDATE public.charges SET resolve_at = clock_timestamp() WHERE idempotency_key = {key}
            """);
        using var lookup = await restartedClient.GetAsync("/charges/" + key);
        Assert.Equal(new ChargeReply(chargeId, "Approved"), await lookup.Content.ReadFromJsonAsync<ChargeReply>());
        using var replay = await SendAsync(restartedClient, key, reservation, "Timeout", "0119");
        Assert.Equal(new ChargeReply(chargeId, "Approved"), await replay.Content.ReadFromJsonAsync<ChargeReply>());

        using var loadTest = await SendAsync(restartedClient, Guid.NewGuid().ToString("N"), reservation, "Approved", "4242");
        Assert.Equal("Declined", (await loadTest.Content.ReadFromJsonAsync<ChargeReply>())!.Status);
        Assert.Equal(1, await database.Charges.CountAsync(item => item.IdempotencyKey == key));
    }

    [Fact]
    public async Task DevelopmentErrorResponseHidesProviderCredentialsAndDatabaseDetails()
    {
        using var host = new MockFactory(fixture, failConnection: true);
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("X-PaymentMock-Key", ServiceKey);
        using var reply = await client.GetAsync("/charges/" + Guid.NewGuid().ToString("N"));
        Assert.Equal(HttpStatusCode.InternalServerError, reply.StatusCode);
        var body = await reply.Content.ReadAsStringAsync();
        Assert.DoesNotContain(ServiceKey, body);
        Assert.DoesNotContain("Npgsql", body);
        Assert.DoesNotContain("password authentication failed", body);
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string key, Guid reservationId, string scenario,
        string cardLastFour, decimal amount = 20m, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/charges")
        {
            Content = JsonContent.Create(new { reservationId, amount, currency = "USD", scenario, cardLastFour })
        };
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request, cancellationToken);
    }

    private sealed record ChargeReply(Guid Id, string Status);

    private sealed class MockFactory(PaymentMockPostgresFixture postgres, int randomDeclinePercent = 0, bool failConnection = false)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            var connection = new NpgsqlConnectionStringBuilder(postgres.RuntimeConnectionString);
            builder.UseEnvironment(failConnection ? "Development" : "Testing");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Postgres:Host"] = connection.Host,
                    ["Postgres:Port"] = connection.Port.ToString(CultureInfo.InvariantCulture),
                    ["Postgres:Database"] = connection.Database,
                    ["Postgres:Username"] = connection.Username,
                    ["Postgres:Password"] = failConnection ? Guid.NewGuid().ToString("N") : connection.Password,
                    ["PaymentMock:ServiceKey"] = ServiceKey,
                    ["PaymentMock:RandomDeclinePercent"] = randomDeclinePercent.ToString(CultureInfo.InvariantCulture)
                }));
        }
    }
}
