using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DealDrop.Infrastructure.Persistence.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DealDrop.IntegrationTests;

[Collection(AuthApiCollection.Name)]
public sealed partial class AuthenticationApiTests(PostgreSqlFixture postgres)
    : IClassFixture<PostgreSqlFixture>, IAsyncLifetime
{
    private const string Register = "/api/v1/auth/register";
    private const string Login = "/api/v1/auth/login";
    private const string Logout = "/api/v1/auth/logout";
    private const string Me = "/api/v1/auth/me";
    private const string Users = "/api/v1/users";
    private readonly AuthApiFactory _api = new(postgres);
    private readonly string _password = "Password for this test " + Guid.NewGuid().ToString("N");

    public async Task InitializeAsync()
    {
        await postgres.ResetAccountsAsync();
        await using var scope = _api.Services.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in new[] { "Admin", "DealManager", "Customer" })
        {
            var result = await roles.CreateAsync(new IdentityRole<Guid>(role) { Id = Guid.NewGuid() });
            Assert.True(result.Succeeded);
        }
    }

    public Task DisposeAsync() => _api.DisposeAsync().AsTask();

    [Fact]
    public async Task RegistrationCreatesOnlyACustomerWithoutASession()
    {
        using var browser = _api.CreateBrowser();
        using var result = await browser.SendAsync(HttpMethod.Post, Register,
            new { fullName = "Example Customer", email = "Customer@Example.test", password = _password, role = "Admin" });

        var user = await ReadUserAsync(result, HttpStatusCode.Created);
        Assert.Equal("Customer", user.Role);
        Assert.True(user.IsActive);
        Assert.Null(browser.SessionToken);
        await using var database = postgres.CreateRuntimeContext();
        Assert.Equal("CUSTOMER@EXAMPLE.TEST", await database.Users.Select(account => account.NormalizedEmail).SingleAsync());
        Assert.Equal(1, await database.UserRoles.CountAsync());
        Assert.False(await database.Sessions.AnyAsync());
    }

    [Theory]
    [InlineData("", "customer@example.test", true)]
    [InlineData("Example Customer", "not-an-email", true)]
    [InlineData("Example Customer", "customer@example.test", false)]
    public async Task RegistrationRejectsInvalidInputs(string fullName, string email, bool useValidPassword)
    {
        using var browser = _api.CreateBrowser();
        using var result = await browser.SendAsync(HttpMethod.Post, Register,
            new { fullName, email, password = useValidPassword ? _password : "too short" });

        await AssertProblemAsync(result, HttpStatusCode.BadRequest, "VALIDATION_FAILED");
        await using var database = postgres.CreateRuntimeContext();
        Assert.False(await database.Users.AnyAsync());
    }

    [Fact]
    public async Task ConcurrentRegistrationKeepsOneUserWithOneRoleAndRejectsSubsequentDuplicates()
    {
        using var browser = _api.CreateBrowser();
        using var secondBrowser = _api.CreateBrowser();
        await Task.WhenAll(browser.GetCsrfAsync(), secondBrowser.GetCsrfAsync());
        var results = await Task.WhenAll(
            RegisterAsync(browser, "repeat@example.test"), RegisterAsync(secondBrowser, "REPEAT@example.test"));
        using var created = Assert.Single(results, response => response.StatusCode == HttpStatusCode.Created);
        using var conflict = Assert.Single(results, response => response.StatusCode == HttpStatusCode.Conflict);
        await AssertProblemAsync(conflict, HttpStatusCode.Conflict, "EMAIL_ALREADY_EXISTS");
        using var duplicate = await RegisterAsync(browser, "Repeat@example.test");
        await AssertProblemAsync(duplicate, HttpStatusCode.Conflict, "EMAIL_ALREADY_EXISTS");

        await using var database = postgres.CreateRuntimeContext();
        Assert.Equal(1, await database.Users.CountAsync());
        Assert.Equal(1, await database.UserRoles.CountAsync());
    }

    [Fact]
    public async Task SuccessfulLoginSetsSecureCookiesAndPersistsOnlyTheSessionDigest()
    {
        var id = await CreateAccountAsync("customer@example.test", "Customer");
        using var browser = _api.CreateBrowser();
        var previousCsrf = await browser.GetCsrfAsync();
        using var result = await LoginAsync(browser, "CUSTOMER@example.test");

        var user = await ReadUserAsync(result, HttpStatusCode.OK);
        Assert.Equal(id, user.Id);
        Assert.Equal("Customer", user.Role);
        Assert.Equal(previousCsrf, browser.CsrfToken);
        var cookies = result.Headers.GetValues("Set-Cookie");
        var sessionHeader = Assert.Single(cookies, value => value.StartsWith(TestBrowser.SessionCookie + "="));
        Assert.True(sessionHeader.Contains("; secure", StringComparison.OrdinalIgnoreCase));
        Assert.True(sessionHeader.Contains("; httponly", StringComparison.OrdinalIgnoreCase));
        Assert.True(sessionHeader.Contains("; samesite=lax", StringComparison.OrdinalIgnoreCase));
        Assert.True(sessionHeader.Contains("; path=/", StringComparison.OrdinalIgnoreCase));
        Assert.False(sessionHeader.Contains("; domain=", StringComparison.OrdinalIgnoreCase));
        Assert.True(sessionHeader.Contains("; expires=", StringComparison.OrdinalIgnoreCase)
                    || sessionHeader.Contains("; max-age=", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(cookies, value => value.StartsWith(TestBrowser.RequestTokenCookie + "="));
        using var refreshed = await browser.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.NoContent, refreshed.StatusCode);
        Assert.NotEqual(previousCsrf, browser.CsrfToken);
        var requestTokenHeader = Assert.Single(refreshed.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith(TestBrowser.RequestTokenCookie + "="));
        Assert.True(requestTokenHeader.Contains("; secure", StringComparison.OrdinalIgnoreCase));
        Assert.False(requestTokenHeader.Contains("; httponly", StringComparison.OrdinalIgnoreCase));

        await using var database = postgres.CreateRuntimeContext();
        var session = await database.Sessions.SingleAsync();
        var token = Assert.IsType<string>(browser.SessionToken);
        Assert.Equal(32, Convert.FromHexString(token).Length);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(token))), session.SessionTokenHash);
        Assert.Equal(id, session.UserId);
        Assert.Equal(TimeSpan.FromHours(8), session.ExpiresAt - session.CreatedAt);

        using var me = await browser.GetAsync(Me);
        Assert.Equal(user, await ReadUserAsync(me, HttpStatusCode.OK));
    }

    [Fact]
    public async Task WrongUnknownAndInactiveLoginsReturnTheSameErrorAndCreateNoSessions()
    {
        await CreateAccountAsync("active@example.test", "Customer");
        await CreateAccountAsync("inactive@example.test", "Customer", isActive: false);
        using var browser = _api.CreateBrowser();
        using var wrong = await LoginAsync(browser, "active@example.test", "Wrong test password phrase");
        using var unknown = await LoginAsync(browser, "missing@example.test");
        using var inactive = await LoginAsync(browser, "inactive@example.test");

        var title = await AssertProblemAsync(wrong, HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS");
        Assert.Equal(title, await AssertProblemAsync(unknown, HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS"));
        Assert.Equal(title, await AssertProblemAsync(inactive, HttpStatusCode.Unauthorized, "INVALID_CREDENTIALS"));
        await using var database = postgres.CreateRuntimeContext();
        Assert.False(await database.Sessions.AnyAsync());
        Assert.Null(browser.SessionToken);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("tampered")]
    [InlineData("expired")]
    [InlineData("revoked")]
    public async Task ProtectedRequestsRejectInvalidSessions(string state)
    {
        using var browser = _api.CreateBrowser();
        if (state != "missing")
        {
            await CreateAccountAsync("customer@example.test", "Customer");
            using var result = await LoginAsync(browser, "customer@example.test");
            Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        }

        await using var database = postgres.CreateRuntimeContext();
        var now = DateTimeOffset.UtcNow;
        switch (state)
        {
            case "tampered":
                browser.SetSessionToken(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)));
                break;
            case "expired":
                await database.Sessions.ExecuteUpdateAsync(setters => setters
                    .SetProperty(session => session.CreatedAt, now.AddHours(-2))
                    .SetProperty(session => session.ExpiresAt, now.AddHours(-1)));
                break;
            case "revoked":
                await database.Sessions.ExecuteUpdateAsync(setters => setters.SetProperty(session => session.RevokedAt, now));
                break;
        }

        using var me = await browser.GetAsync(Me);
        await AssertProblemAsync(me, HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task LogoutRevokesTheOriginalCredentialAndClearsTheCookie()
    {
        await CreateAccountAsync("customer@example.test", "Customer");
        using var browser = await LoggedInAsync("customer@example.test");
        var original = Assert.IsType<string>(browser.SessionToken);

        using var result = await browser.SendAsync(HttpMethod.Post, Logout);
        Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        Assert.Null(browser.SessionToken);
        await using var database = postgres.CreateRuntimeContext();
        Assert.NotNull(await database.Sessions.Select(session => session.RevokedAt).SingleAsync());

        using var replay = _api.CreateBrowser();
        replay.SetSessionToken(original);
        using var me = await replay.GetAsync(Me);
        await AssertProblemAsync(me, HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
        using var repeatedLogout = await replay.SendAsync(HttpMethod.Post, Logout, useCsrf: false);
        await AssertProblemAsync(repeatedLogout, HttpStatusCode.Unauthorized, "UNAUTHENTICATED");
    }

    [Fact]
    public async Task CsrfTokensAreRequiredAndAreRenewedWhenAuthenticationChanges()
    {
        await CreateAccountAsync("customer@example.test", "Customer");
        using var browser = _api.CreateBrowser();
        var credentials = new { email = "customer@example.test", password = _password };
        using var missing = await browser.SendAsync(HttpMethod.Post, Login, credentials, useCsrf: false);
        await AssertProblemAsync(missing, HttpStatusCode.BadRequest, "CSRF_VALIDATION_FAILED");

        using var csrf = await browser.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.NoContent, csrf.StatusCode);
        var firstToken = Assert.IsType<string>(browser.CsrfToken);
        var antiCookie = Assert.Single(csrf.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith(TestBrowser.AntiforgeryCookie + "="));
        Assert.True(antiCookie.Contains("; httponly", StringComparison.OrdinalIgnoreCase));
        Assert.True(antiCookie.Contains("; secure", StringComparison.OrdinalIgnoreCase));
        using var invalid = await browser.SendAsync(HttpMethod.Post, Login, credentials, csrfOverride: "invalid");
        await AssertProblemAsync(invalid, HttpStatusCode.BadRequest, "CSRF_VALIDATION_FAILED");

        using var valid = await browser.SendAsync(HttpMethod.Post, Login, credentials);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        using var stale = await browser.SendAsync(HttpMethod.Post, Logout, csrfOverride: firstToken);
        await AssertProblemAsync(stale, HttpStatusCode.BadRequest, "CSRF_VALIDATION_FAILED");
        var signedInToken = await browser.GetCsrfAsync();
        using var logout = await browser.SendAsync(HttpMethod.Post, Logout);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.NotEqual(signedInToken, await browser.GetCsrfAsync());
    }

    [Fact]
    public async Task LoginLimitsAttemptsForAnIdentifierAcrossEmailCaseVariants()
    {
        using var browser = _api.CreateBrowser();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var email = attempt % 2 == 0 ? "missing@example.test" : "MISSING@example.test";
            using var unauthorized = await LoginAsync(browser, email);
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        }

        using var limited = await LoginAsync(browser, "Missing@Example.test");
        await AssertProblemAsync(limited, HttpStatusCode.TooManyRequests, "RATE_LIMIT_EXCEEDED");
        using var different = await LoginAsync(browser, "different@example.test");
        Assert.Equal(HttpStatusCode.Unauthorized, different.StatusCode);
    }

    private Task<HttpResponseMessage> RegisterAsync(TestBrowser browser, string email) =>
        browser.SendAsync(HttpMethod.Post, Register, new { fullName = "Example Customer", email, password = _password });

    private Task<HttpResponseMessage> LoginAsync(TestBrowser browser, string email, string? password = null) =>
        browser.SendAsync(HttpMethod.Post, Login, new { email, password = password ?? _password });

    private async Task<TestBrowser> LoggedInAsync(string email)
    {
        var browser = _api.CreateBrowser();
        using var signedIn = await LoginAsync(browser, email);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        await browser.GetCsrfAsync();
        return browser;
    }

    private async Task<Guid> CreateAccountAsync(string email, string role, bool isActive = true)
    {
        await using var scope = _api.Services.CreateAsyncScope();
        var accounts = scope.ServiceProvider.GetRequiredService<UserManager<DealDropUser>>();
        var now = DateTimeOffset.UtcNow;
        var account = new DealDropUser
        {
            Id = Guid.NewGuid(), FullName = "Example User", Email = email, UserName = email,
            IsActive = isActive, CreatedAt = now, UpdatedAt = now, DeactivatedAt = isActive ? null : now
        };
        Assert.True((await accounts.CreateAsync(account, _password)).Succeeded);
        Assert.True((await accounts.AddToRoleAsync(account, role)).Succeeded);
        return account.Id;
    }

    private static async Task<UserResponse> ReadUserAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        var payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "email", "fullName", "id", "isActive", "role" },
            payload.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        return new UserResponse(payload.GetProperty("id").GetGuid(), payload.GetProperty("fullName").GetString()!,
            payload.GetProperty("email").GetString()!, payload.GetProperty("role").GetString()!,
            payload.GetProperty("isActive").GetBoolean());
    }

    private static async Task<string?> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(problem.GetProperty("traceId").GetString()));
        return problem.GetProperty("title").GetString();
    }

    private sealed record UserResponse(Guid Id, string FullName, string Email, string Role, bool IsActive);
}
