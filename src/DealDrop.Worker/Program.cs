using DealDrop.Infrastructure.Persistence;
using DealDrop.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddDealDropPersistence(builder.Configuration);
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
