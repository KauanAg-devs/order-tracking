using OrderTracking.Application;
using OrderTracking.Infrastructure;
using OrderTracking.Infrastructure.Persistence;
using OrderTracking.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// A ordem importa: o banco precisa estar pronto antes de começar a consumir.
builder.Services.AddHostedService<DatabaseInitializer>();
builder.Services.AddHostedService<OrderConsumer>();

var host = builder.Build();
host.Run();
