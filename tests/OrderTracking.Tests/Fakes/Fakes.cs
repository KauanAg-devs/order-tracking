using System.Collections.Concurrent;
using OrderTracking.Application.Abstractions;
using OrderTracking.Application.Contracts;
using OrderTracking.Application.Exceptions;
using OrderTracking.Domain;

namespace OrderTracking.Tests.Fakes;

public sealed class InMemoryOrderRepository : IOrderRepository
{
    public ConcurrentDictionary<Guid, Order> Orders { get; } = new();
    public int GetByIdCalls { get; private set; }

    public Task<Order?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        GetByIdCalls++;
        return Task.FromResult(Orders.TryGetValue(id, out var order) ? order : null);
    }

    public Task<IReadOnlyList<Order>> ListAsync(int page, int pageSize, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Order>>(Orders.Values
            .OrderByDescending(o => o.DataPedido)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList());

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Orders.ContainsKey(id));

    public Task AddAsync(Order order, CancellationToken cancellationToken)
    {
        Orders[order.Id] = order;
        return Task.CompletedTask;
    }
}

public sealed class InMemoryOrderCache : IOrderCache
{
    public ConcurrentDictionary<Guid, OrderResponse> Items { get; } = new();
    public bool ThrowOnAccess { get; set; }

    public Task<OrderResponse?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        if (ThrowOnAccess) throw new InvalidOperationException("cache fora do ar");
        return Task.FromResult(Items.TryGetValue(id, out var o) ? o : null);
    }

    public Task SetAsync(OrderResponse order, CancellationToken cancellationToken)
    {
        if (ThrowOnAccess) throw new InvalidOperationException("cache fora do ar");
        Items[order.Id] = order;
        return Task.CompletedTask;
    }
}

public sealed class InMemoryOrderPublisher : IOrderPublisher
{
    public ConcurrentQueue<OrderCreatedMessage> Published { get; } = new();
    public bool BrokerDown { get; set; }

    public Task PublishAsync(OrderCreatedMessage message, CancellationToken cancellationToken)
    {
        if (BrokerDown)
            throw new MessagingUnavailableException("Broker indisponível");
        Published.Enqueue(message);
        return Task.CompletedTask;
    }
}

public sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
