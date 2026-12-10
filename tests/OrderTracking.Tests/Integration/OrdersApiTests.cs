using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using OrderTracking.Application.Abstractions;
using OrderTracking.Application.Contracts;
using OrderTracking.Domain;
using OrderTracking.Tests.Fakes;

namespace OrderTracking.Tests.Integration;

/// <summary>Sobe a API em memória, trocando SQL Server/MongoDB/RabbitMQ por fakes.</summary>
public sealed class OrdersApiFactory : WebApplicationFactory<Program>
{
    public InMemoryOrderRepository Repository { get; } = new();
    public InMemoryOrderCache Cache { get; } = new();
    public InMemoryOrderPublisher Publisher { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IHostedService>();
            services.RemoveAll<IOrderRepository>();
            services.RemoveAll<IOrderCache>();
            services.RemoveAll<IOrderPublisher>();

            services.AddSingleton<IOrderRepository>(Repository);
            services.AddSingleton<IOrderCache>(Cache);
            services.AddSingleton<IOrderPublisher>(Publisher);
        });
    }
}

public class OrdersApiTests(OrdersApiFactory factory) : IClassFixture<OrdersApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task PostOrders_Valid_Returns202AndPublishes()
    {
        var id = Guid.NewGuid();

        var response = await _client.PostAsJsonAsync("/orders", new { id, cliente = "Maria", valor = 10.5m, dataPedido = DateTime.UtcNow });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal($"/orders/{id}", response.Headers.Location?.OriginalString);
        var body = await response.Content.ReadFromJsonAsync<OrderResponse>();
        Assert.Equal("Pending", body!.Status);
        Assert.Contains(factory.Publisher.Published, m => m.Id == id);
    }

    [Fact]
    public async Task PostOrders_Invalid_Returns400WithErrors()
    {
        var response = await _client.PostAsJsonAsync("/orders", new { cliente = "", valor = 0 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Http.HttpValidationProblemDetails>();
        Assert.Contains("Cliente", problem!.Errors.Keys);
        Assert.Contains("Valor", problem.Errors.Keys);
    }

    [Fact]
    public async Task PostOrders_BrokerDown_Returns503ProblemDetails()
    {
        factory.Publisher.BrokerDown = true;
        try
        {
            var response = await _client.PostAsJsonAsync("/orders", new { cliente = "Maria", valor = 10m });

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ProblemDetails>();
            Assert.True(problem!.Extensions.ContainsKey("traceId"));
        }
        finally
        {
            factory.Publisher.BrokerDown = false;
        }
    }

    [Fact]
    public async Task GetOrderById_Unknown_Returns404()
    {
        var response = await _client.GetAsync($"/orders/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetOrderById_Persisted_Returns200()
    {
        var order = Order.Create(Guid.NewGuid(), "João", 42m, DateTime.UtcNow, DateTime.UtcNow);
        await factory.Repository.AddAsync(order, CancellationToken.None);

        var result = await _client.GetFromJsonAsync<OrderResponse>($"/orders/{order.Id}");

        Assert.Equal(order.Id, result!.Id);
        Assert.Equal("Processed", result.Status);
    }

    [Fact]
    public async Task GetOrders_ReturnsList()
    {
        await factory.Repository.AddAsync(Order.Create(Guid.NewGuid(), "Lista", 1m, DateTime.UtcNow, DateTime.UtcNow), CancellationToken.None);

        var result = await _client.GetFromJsonAsync<List<OrderResponse>>("/orders");

        Assert.NotNull(result);
        Assert.Contains(result, o => o.Cliente == "Lista");
    }
}
