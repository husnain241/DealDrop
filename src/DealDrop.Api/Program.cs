using System.Net;
using DealDrop.Api.Security;
using DealDrop.Application.Deals;
using DealDrop.Infrastructure.Accounts;
using DealDrop.Infrastructure.Deals;
using DealDrop.Infrastructure.Payments;
using DealDrop.Infrastructure.Reservations;
using DealDrop.Infrastructure.Persistence;
using DealDrop.Infrastructure.Waitlist;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.OpenApi;

var seedDemoAccounts = args.Contains("--seed-demo-accounts", StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(arg => arg != "--seed-demo-accounts").ToArray());
builder.Services.AddDealDropPersistence(builder.Configuration);
builder.Services.AddDealDropAccounts(builder.Configuration);
builder.Services.AddDealManagement();
builder.Services.AddDealAnalytics();
builder.Services.AddReservationManagement();
builder.Services.AddPaymentManagement();
builder.Services.AddWaitlistManagement();

var protection = builder.Services.AddDataProtection().SetApplicationName("DealDrop");
if (builder.Configuration["DataProtection:KeyPath"] is { Length: > 0 } keyPath)
{
    protection.PersistKeysToFileSystem(new DirectoryInfo(keyPath));
}

var knownProxy = builder.Configuration["ReverseProxy:KnownProxy"];
if (knownProxy is not null)
{
    var proxyAddress = IPAddress.Parse(knownProxy);
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(proxyAddress);
    });
}

builder.Services.AddAuthentication(SessionAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization(AccessPolicies.Configure);
builder.Services.AddSingleton<IAuthorizationHandler, ResourceAccessHandler>();
builder.Services.AddSingleton<AuthAbuseLimits>();
builder.Services.AddScoped<BrowserAntiforgery>();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = BrowserAntiforgery.Header;
    options.Cookie.Name = "__Host-dealdrop-antiforgery";
    options.Cookie.Path = "/";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
});
builder.Services.AddControllers(options => options.Filters.AddService<BrowserAntiforgery>())
    .ConfigureApiBehaviorOptions(options => options.InvalidModelStateResponseFactory = context =>
        ApiProblems.Result(context.HttpContext, 400, "VALIDATION_FAILED", "The request is invalid"));
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddOpenApi(options => options.AddSchemaTransformer((schema, context, _) =>
{
    // The reconciliation responses always write counts as decimal strings.
    if ((context.JsonTypeInfo.Type == typeof(StockBalances) || context.JsonTypeInfo.Type == typeof(ReservationStockTotals)) &&
        schema.Properties is { } properties)
    {
        foreach (var quantity in properties.Values.OfType<OpenApiSchema>())
        {
            quantity.Type = JsonSchemaType.String;
            quantity.Format = null;
        }
    }

    return Task.CompletedTask;
}));

var app = builder.Build();

if (seedDemoAccounts)
{
    if (!app.Environment.IsDevelopment())
    {
        throw new InvalidOperationException("Demo seeding requires the Development environment.");
    }

    await using var scope = app.Services.CreateAsyncScope();
    var seeder = scope.ServiceProvider.GetRequiredService<DemoAccountSeeder>();
    var config = app.Configuration.GetSection("DemoAccounts");
    var count = await seeder.SeedAsync(config["AdminPassword"], config["ManagerPassword"], config["ReviewerPassword"],
        config["TestCustomerPassword"], app.Lifetime.ApplicationStopping);
    app.Logger.LogInformation("Created {AccountCount} demo accounts", count);
    var deals = scope.ServiceProvider.GetRequiredService<DemoDealSeeder>();
    var dealCount = await deals.SeedAsync(app.Lifetime.ApplicationStopping);
    app.Logger.LogInformation("Created {DealCount} demo deals", dealCount);
    return;
}

if (knownProxy is not null)
{
    app.UseForwardedHeaders();
}

app.UseExceptionHandler();
app.Use(ApiProblems.HandleAsync);
app.UseRouting();
app.Use(async (context, next) =>
{
    if (context.GetEndpoint()?.Metadata.GetMetadata<PublicCredentialRequestAttribute>() is not null)
    {
        context.RequestServices.GetRequiredService<AuthAbuseLimits>().CheckClient(context.Connection.RemoteIpAddress);
        if (context.Request.ContentLength > AuthAbuseLimits.RequestBytes)
        {
            await ApiProblems.WriteAsync(context, 413, "REQUEST_TOO_LARGE", "The request body is too large");
            return;
        }
    }

    await next(context);
});
app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapControllers();
app.MapGet("/health", async (HealthCheckService healthChecks, CancellationToken cancellationToken) =>
{
    var report = await healthChecks.CheckHealthAsync(cancellationToken);
    var statusCode = report.Status == HealthStatus.Unhealthy
        ? StatusCodes.Status503ServiceUnavailable
        : StatusCodes.Status200OK;
    return Results.Text(report.Status.ToString(), statusCode: statusCode);
})
.AllowAnonymous()
.Produces<string>(StatusCodes.Status200OK, "text/plain")
.Produces<string>(StatusCodes.Status503ServiceUnavailable, "text/plain");

app.Run();

public partial class Program;
