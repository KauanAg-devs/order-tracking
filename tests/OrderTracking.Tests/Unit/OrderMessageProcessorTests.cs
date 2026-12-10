using Microsoft.Extensions.Logging.Abstractions;
using OrderTracking.Application.Contracts;
using OrderTracking.Application.Services;
using OrderTracking.Domain;
using OrderTracking.Tests.Fakes;

namespace OrderTracking.Tests.Unit;

public class OrderMessageProcessorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemoryOrderRepository _repository = new();
    private readonly InMemoryOrderCache _cache = new();

    private OrderMessageProcessor CreateSut() =>
        new(_repository, _cache, new FixedTimeProvider(Now), NullLogger<OrderMessageProcessor>.Instance);

    private static OrderCreatedMessage NewMessage() =>
        new(Guid.NewGuid(), "Maria", 99.9m, Now.UtcDateTime.AddMinutes(-5), Now.UtcDateTime.AddSeconds(-1));

    [Fact]
    public async Task ProcessAsync_NewMessage_PersistsAndUpdatesCache()
    {
        var message = NewMessage();

        var result = await CreateSut().ProcessAsync(message, CancellationToken.None);

        Assert.Equal(ProcessingResult.Persisted, result);
        var order = _repository.Orders[message.Id];
        Assert.Equal(OrderStatus.Processed, order.Status);
        Assert.Equal(Now.UtcDateTime, order.ProcessadoEm);
        Assert.Equal("Processed", _cache.Items[message.Id].Status);
    }

    [Fact]
    public async Task ProcessAsync_SameMessageTwice_IsIdempotent()
    {
        var message = NewMessage();
        var sut = CreateSut();

        await sut.ProcessAsync(message, CancellationToken.None);
        var second = await sut.ProcessAsync(message, CancellationToken.None);

        Assert.Equal(ProcessingResult.Duplicate, second);
        Assert.Single(_repository.Orders);
    }

    [Fact]
    public async Task ProcessAsync_CacheDown_StillPersists()
    {
        _cache.ThrowOnAccess = true;
        var message = NewMessage();

        var result = await CreateSut().ProcessAsync(message, CancellationToken.None);

        Assert.Equal(ProcessingResult.Persisted, result);
        Assert.True(_repository.Orders.ContainsKey(message.Id));
    }

    [Fact]
    public async Task ProcessAsync_InvalidMessage_Throws()
    {
        var message = NewMessage() with { Valor = 0 };
        await Assert.ThrowsAnyAsync<ArgumentException>(() => CreateSut().ProcessAsync(message, CancellationToken.None));
        Assert.Empty(_repository.Orders);
    }
}
