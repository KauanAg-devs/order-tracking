using Microsoft.Extensions.Logging.Abstractions;
using OrderTracking.Application.Contracts;
using OrderTracking.Application.Services;
using OrderTracking.Domain;
using OrderTracking.Tests.Fakes;

namespace OrderTracking.Tests.Unit;

public class OrderServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemoryOrderRepository _repository = new();
    private readonly InMemoryOrderCache _cache = new();
    private readonly InMemoryOrderPublisher _publisher = new();

    private OrderService CreateSut() =>
        new(_repository, _cache, _publisher, new FixedTimeProvider(Now), NullLogger<OrderService>.Instance);

    [Fact]
    public async Task CreateAsync_PublishesMessageAndCachesPendingStatus()
    {
        var id = Guid.NewGuid();

        var result = await CreateSut().CreateAsync(new CreateOrderRequest(id, " João ", 50.5m, null), CancellationToken.None);

        var message = Assert.Single(_publisher.Published);
        Assert.Equal(id, message.Id);
        Assert.Equal("João", message.Cliente);
        Assert.Equal(Now.UtcDateTime, message.DataPedido);   // data padrão = agora
        Assert.Equal("Pending", result.Status);
        Assert.Equal("Pending", _cache.Items[id].Status);
        Assert.Empty(_repository.Orders);                     // persistência é responsabilidade do consumer
    }

    [Fact]
    public async Task CreateAsync_WithoutId_GeneratesOne()
    {
        var result = await CreateSut().CreateAsync(new CreateOrderRequest(null, "Ana", 1m, null), CancellationToken.None);
        Assert.NotEqual(Guid.Empty, result.Id);
    }

    [Fact]
    public async Task CreateAsync_CacheDown_StillPublishes()
    {
        _cache.ThrowOnAccess = true;

        var result = await CreateSut().CreateAsync(new CreateOrderRequest(null, "Ana", 1m, null), CancellationToken.None);

        Assert.Single(_publisher.Published);
        Assert.Equal("Pending", result.Status);
    }

    [Fact]
    public async Task GetByIdAsync_CacheHit_DoesNotQuerySql()
    {
        var id = Guid.NewGuid();
        _cache.Items[id] = new OrderResponse(id, "Ana", 10m, Now.UtcDateTime, "Processed");

        var result = await CreateSut().GetByIdAsync(id, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(0, _repository.GetByIdCalls);
    }

    [Fact]
    public async Task GetByIdAsync_CacheMiss_FallsBackToSqlAndPopulatesCache()
    {
        var order = Order.Create(Guid.NewGuid(), "Ana", 10m, Now.UtcDateTime, Now.UtcDateTime);
        await _repository.AddAsync(order, CancellationToken.None);

        var result = await CreateSut().GetByIdAsync(order.Id, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal("Processed", result.Status);
        Assert.Equal(1, _repository.GetByIdCalls);
        Assert.True(_cache.Items.ContainsKey(order.Id));
    }

    [Fact]
    public async Task GetByIdAsync_CacheDown_FallsBackToSql()
    {
        var order = Order.Create(Guid.NewGuid(), "Ana", 10m, Now.UtcDateTime, Now.UtcDateTime);
        await _repository.AddAsync(order, CancellationToken.None);
        _cache.ThrowOnAccess = true;

        var result = await CreateSut().GetByIdAsync(order.Id, CancellationToken.None);

        Assert.NotNull(result);
    }

    [Fact]
    public async Task GetByIdAsync_NotFound_ReturnsNull()
    {
        Assert.Null(await CreateSut().GetByIdAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task ListAsync_ClampsPageSize()
    {
        for (var i = 0; i < 150; i++)
            await _repository.AddAsync(Order.Create(Guid.NewGuid(), $"C{i}", 1m, Now.UtcDateTime.AddMinutes(i), Now.UtcDateTime), CancellationToken.None);

        var result = await CreateSut().ListAsync(page: 0, pageSize: 1000, CancellationToken.None);

        Assert.Equal(OrderService.MaxPageSize, result.Count);
    }
}
