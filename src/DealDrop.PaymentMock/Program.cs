using DealDrop.PaymentMock;
using DealDrop.PaymentMock.Persistence;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddOptions<ChargeOptions>().BindConfiguration("PaymentMock")
    .Validate(options => options.IsValid(), "Invalid mock charge delays or probabilities.").ValidateOnStart();
builder.Services.AddDbContext<PaymentMockDbContext>(options =>
    PaymentMockPostgres.Configure(options, builder.Configuration));

var app = builder.Build();
app.UseExceptionHandler();
app.MapCharges();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/health", async (HealthCheckService healthChecks, CancellationToken cancellationToken) =>
{
    var report = await healthChecks.CheckHealthAsync(cancellationToken);
    var statusCode = report.Status == HealthStatus.Unhealthy
        ? StatusCodes.Status503ServiceUnavailable
        : StatusCodes.Status200OK;

    return Results.Text(report.Status.ToString(), statusCode: statusCode);
})
.Produces<string>(StatusCodes.Status200OK, "text/plain")
.Produces<string>(StatusCodes.Status503ServiceUnavailable, "text/plain");

app.Run();

public partial class Program;
