using OrderTracking.Api.Endpoints;
using OrderTracking.Api.ErrorHandling;
using OrderTracking.Application;
using OrderTracking.Infrastructure;
using Scalar.AspNetCore;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddHealthChecks().AddInfrastructureHealthChecks();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddOpenApi();

// Permite que um frontend SPA (ex.: React/Angular em localhost:3000) chame a API diretamente.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? ["http://localhost:3000"];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
    policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseSerilogRequestLogging();   // 1 log estruturado por requisição (método, rota, status, duração)
app.UseCors();

app.MapOpenApi();                 // /openapi/v1.json
app.MapScalarApiReference();      // /scalar  (UI para testar a API)

app.MapGet("/", () => Results.Redirect("/scalar")).ExcludeFromDescription();
app.MapOrderEndpoints();
app.MapDefaultEndpoints();

app.Run();

// Exposto para testes de integração (WebApplicationFactory).
public partial class Program;
