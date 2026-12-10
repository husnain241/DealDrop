using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DealDrop.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AuthApiCollection
{
    public const string Name = "Authentication API";
}

internal sealed class AuthApiFactory(PostgreSqlFixture postgres, Action<IServiceCollection>? configure = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(postgres.CreateRuntimeSettings()));
        builder.ConfigureTestServices(services =>
        {
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            configure?.Invoke(services);
        });
    }

    public TestBrowser CreateBrowser() => new(CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = false
    }));
}

internal sealed class TestBrowser(HttpClient client) : IDisposable
{
    public const string SessionCookie = "__Host-dealdrop-session";
    public const string AntiforgeryCookie = "__Host-dealdrop-antiforgery";
    public const string RequestTokenCookie = "XSRF-TOKEN";
    private const string CsrfHeader = "X-XSRF-TOKEN";
    private readonly CookieContainer _cookies = new();

    public string? CsrfToken => CookieValue(RequestTokenCookie);
    public string? SessionToken => CookieValue(SessionCookie);

    public void SetSessionToken(string token) =>
        _cookies.Add(client.BaseAddress!, new Cookie(SessionCookie, token, "/") { Secure = true, HttpOnly = true });

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(HttpMethod.Get, path, useCsrf: false);

    public async Task<string> GetCsrfAsync()
    {
        using var response = await GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return Assert.IsType<string>(CsrfToken);
    }

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        object? body = null,
        bool useCsrf = true,
        string? csrfOverride = null,
        string? idempotencyKey = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
            await request.Content.LoadIntoBufferAsync();
        }

        if (useCsrf)
        {
            var token = csrfOverride ?? CsrfToken ?? await GetCsrfAsync();
            request.Headers.TryAddWithoutValidation(CsrfHeader, token);
        }

        var uri = new Uri(client.BaseAddress!, path);
        var cookieHeader = _cookies.GetCookieHeader(uri);
        if (cookieHeader.Length != 0)
        {
            request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
        }

        var response = await client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var cookie in cookies)
            {
                _cookies.SetCookies(uri, cookie);
            }
        }

        return response;
    }

    public void Dispose() => client.Dispose();

    private string? CookieValue(string name) => _cookies.GetCookies(client.BaseAddress!)[name]?.Value;
}
