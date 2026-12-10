using Microsoft.AspNetCore.DataProtection;
using OrderTracking.Web.Components;
using OrderTracking.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Chaves de Data Protection (antiforgery, circuitos Blazor) persistidas em disco: sobrevivem a restart/deploy
// do container; sem isso, cookies emitidos antes do restart ficam inválidos.
var keysPath = builder.Configuration["DataProtection:KeysPath"];
if (!string.IsNullOrWhiteSpace(keysPath))
{
    builder.Services.AddDataProtection()
        .SetApplicationName("OrderTracking.Web")
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath));
}

var apiBaseUrl = builder.Configuration["OrdersApi:BaseUrl"] ?? "http://localhost:5000/";
builder.Services.AddHttpClient<OrdersApiClient>(client => client.BaseAddress = new Uri(apiBaseUrl))
    .AddStandardResilienceHandler();   // retry, timeout e circuit breaker

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
}

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapDefaultEndpoints();

app.Run();
