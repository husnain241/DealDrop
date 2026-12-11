using DealDrop.Infrastructure.Deals;
using DealDrop.Infrastructure.Payments;
using DealDrop.Infrastructure.Persistence;
using DealDrop.Infrastructure.Reservations;
using DealDrop.Infrastructure.Waitlist;
using DealDrop.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddDealDropPersistence(builder.Configuration);
builder.Services.AddDealManagement();
builder.Services.AddReservationManagement();
builder.Services.AddPaymentManagement();
builder.Services.AddWaitlistManagement();
builder.Services.AddOptions<DealLifecycleOptions>().BindConfiguration("DealLifecycle")
    .Validate(options => options.PollSeconds is >= 1 and <= 300 && options.BatchSize is >= 1 and <= 1000,
        "Deal lifecycle requires a poll interval of 1–300 seconds and batch size of 1–1000.")
    .ValidateOnStart();
builder.Services.AddOptions<ReservationExpirationOptions>().BindConfiguration("ReservationExpiration")
    .Validate(options => options.PollSeconds is >= 1 and <= 300 && options.BatchSize is >= 1 and <= 1000,
        "Reservation expiration requires a poll interval of 1–300 seconds and batch size of 1–1000.")
    .ValidateOnStart();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
