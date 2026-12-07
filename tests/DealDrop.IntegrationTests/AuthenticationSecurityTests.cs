using System.Net;
using DealDrop.Api.Security;
using DealDrop.Application.Accounts;
using DealDrop.Infrastructure.Accounts;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DealDrop.IntegrationTests;

public sealed class AuthenticationSecurityTests
{
    [Fact]
    public void Argon2idUsesUniqueSaltsAndVerifiesOrRejectsHashes()
    {
        var hasher = new Argon2idPasswordHasher();
        var user = new DealDropUser();
        const string password = "Unicode passphrase Î» with spaces";
        var first = hasher.HashPassword(user, password);
        var second = hasher.HashPassword(user, password);

        Assert.StartsWith("$argon2id$v=19$m=32768,t=2,p=1$", first);
        Assert.NotEqual(first.Split('$')[4], second.Split('$')[4]);
        Assert.Equal(PasswordVerificationResult.Success, hasher.VerifyHashedPassword(user, first, password));
        Assert.Equal(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(user, first, password + "!"));
        Assert.Equal(PasswordVerificationResult.Failed, hasher.VerifyHashedPassword(user, "malformed", password));
        Assert.Equal(PasswordVerificationResult.Failed,
            hasher.VerifyHashedPassword(user, first.Replace("m=32768", "m=999999999"), password));
    }

    [Fact]
    public void Argon2idAcceptsAnOlderProfileAndRequestsRehash()
    {
        var algorithm = new NSec.Cryptography.Argon2id(new NSec.Cryptography.Argon2Parameters
        {
            DegreeOfParallelism = 1,
            MemorySize = 19 * 1024,
            NumberOfPasses = 2
        });
        var salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
        const string password = "Legacy profile test passphrase";
        var digest = new byte[32];
        algorithm.DeriveBytes(System.Text.Encoding.UTF8.GetBytes(password), salt, digest);
        var encoded = $"$argon2id$v=19$m=19456,t=2,p=1${Convert.ToBase64String(salt).TrimEnd('=')}${Convert.ToBase64String(digest).TrimEnd('=')}";
        var hasher = new Argon2idPasswordHasher();
        Assert.Equal(PasswordVerificationResult.SuccessRehashNeeded,
            hasher.VerifyHashedPassword(new DealDropUser(), encoded, password));
    }

    [Fact]
    public void IpLimitCanonicalizesMappedAddressesAndLeavesOtherClientsAvailable()
    {
        using var limits = new AuthAbuseLimits(TimeProvider.System);
        var address = IPAddress.Parse("192.0.2.1");
        for (var attempt = 0; attempt < AuthAbuseLimits.IpLimit; attempt++)
        {
            limits.CheckClient(address);
        }

        AssertLimited(() => limits.CheckClient(address.MapToIPv6()));
        limits.CheckClient(IPAddress.Parse("192.0.2.2"));
    }

    [Fact]
    public void IdentifierLimitNormalizesAndCapsStoredPartitions()
    {
        var clock = new TestClock();
        using var limits = new AuthAbuseLimits(clock);
        for (var attempt = 0; attempt < AuthAbuseLimits.IdentifierLimit; attempt++)
        {
            limits.CheckIdentifier(" Sample@example.test ");
        }

        AssertLimited(() => limits.CheckIdentifier("SAMPLE@example.test"));
        for (var partition = 1; partition < AuthAbuseLimits.MaxPartitions; partition++)
        {
            limits.CheckIdentifier($"sample{partition}@example.test");
        }

        AssertLimited(() => limits.CheckIdentifier("extra@example.test"));
        clock.Advance(TimeSpan.FromMinutes(1));
        limits.CheckIdentifier("extra@example.test");
        limits.CheckIdentifier("sample@example.test");
    }

    [Theory]
    [InlineData("register")]
    [InlineData("login")]
    public async Task PublicEndpointsRejectOversizeRequestsAndShareTheHashBudget(string action)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureLogging(logging => logging.ClearProviders().AddConsole());
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Postgres:Username"] = "unused-test-role",
                    ["Postgres:Password"] = Guid.NewGuid().ToString("N")
                }));
            builder.ConfigureTestServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());
        });
        using var browser = new TestBrowser(factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = false
        }));
        await browser.GetCsrfAsync();
        var endpoint = $"/api/v1/auth/{action}";
        using var oversized = await browser.SendAsync(HttpMethod.Post, endpoint,
            new { password = new string('x', AuthAbuseLimits.RequestBytes) });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);

        var limits = factory.Services.GetRequiredService<AuthAbuseLimits>();
        using var first = limits.AcquireHashSlot();
        using var second = limits.AcquireHashSlot();
        var request = new { fullName = "Sample Customer", email = "sample@example.test", password = "Example test passphrase" };
        using var saturated = await browser.SendAsync(HttpMethod.Post, endpoint, request);
        Assert.Equal(HttpStatusCode.TooManyRequests, saturated.StatusCode);
        second.Dispose();
        using var available = limits.AcquireHashSlot();
        Assert.True(available.IsAcquired);
    }

    private static void AssertLimited(Action action) =>
        Assert.Equal("RATE_LIMIT_EXCEEDED", Assert.Throws<AccountException>(action).Code);

    private sealed class TestClock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        public void Advance(TimeSpan duration) => _timestamp += duration.Ticks;
    }
}
