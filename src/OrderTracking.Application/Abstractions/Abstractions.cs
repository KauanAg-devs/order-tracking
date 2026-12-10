using OrderTracking.Application.Contracts;
using OrderTracking.Domain;

namespace OrderTracking.Application.Abstractions;

/// <summary>Persistência relacional (SQL Server).</summary>
public interface IOrderRepository
{
    Task<Order?> GetByIdAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<Order>> ListAsync(int page, int pageSize, CancellationToken cancellationToken);
    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);
    Task AddAsync(Order order, CancellationToken cancellationToken);
}

/// <summary>Cache de leitura rápida (MongoDB).</summary>
public interface IOrderCache
{
    Task<OrderResponse?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task SetAsync(OrderResponse order, CancellationToken cancellationToken);
}

/// <summary>Publicação de mensagens na fila (RabbitMQ).</summary>
public interface IOrderPublisher
{
    Task PublishAsync(OrderCreatedMessage message, CancellationToken cancellationToken);
}
