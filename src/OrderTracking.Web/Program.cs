using OrderTracking.Web.Components;
using OrderTracking.Web.Services;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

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
