using Microsoft.Extensions.Logging;
using OrderTracking.Application.Abstractions;
using OrderTracking.Application.Contracts;
using OrderTracking.Application.Diagnostics;
using OrderTracking.Domain;

namespace OrderTracking.Application.Services;

/// <summary>
/// Casos de uso expostos pela API.
/// - Criação: publica na fila (processamento assíncrono) e grava status "Pending" no cache para rastreio imediato.
/// - Consulta por Id: cache-aside (MongoDB -> SQL Server -> repovoa cache).
/// - Listagem: SQL Server.
/// O cache é opcional: falhas no MongoDB são logadas e a API continua funcionando via SQL Server.
/// </summary>
public sealed class OrderService(
    IOrderRepository repository,
    IOrderCache cache,
    IOrderPublisher publisher,
    TimeProvider timeProvider,
    ILogger<OrderService> logger)
{
    public const int MaxPageSize = 100;

    public async Task<OrderResponse> CreateAsync(CreateOrderRequest request, CancellationToken cancellationToken)
    {
        using var activity = Telemetry.ActivitySource.StartActivity("orders.create");

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var message = new OrderCreatedMessage(
            Id: request.Id ?? Guid.NewGuid(),
            Cliente: request.Cliente!.Trim(),
            Valor: decimal.Round(request.Valor, 2, MidpointRounding.AwayFromZero),
            DataPedido: Order.ToUtc(request.DataPedido ?? now),
            EnviadoEm: now);

        activity?.SetTag("order.id", message.Id);

        await publisher.PublishAsync(message, cancellationToken);
        Telemetry.OrdersReceived.Add(1);

        logger.LogInformation("Pedido {OrderId} do cliente {Cliente} publicado na fila", message.Id, message.Cliente);

        var response = new OrderResponse(message.Id, message.Cliente, message.Valor, message.DataPedido, nameof(OrderStatus.Pending));
        await TrySetCacheAsync(response, cancellationToken);
        return response;
    }

    public async Task<OrderResponse?> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        using var activity = Telemetry.ActivitySource.StartActivity("orders.get");
        activity?.SetTag("order.id", id);

        var cached = await TryGetCacheAsync(id, cancellationToken);
        if (cached is not null)
        {
            Telemetry.CacheHits.Add(1);
            activity?.SetTag("cache.hit", true);
            return cached;
        }

        Telemetry.CacheMisses.Add(1);
        activity?.SetTag("cache.hit", false);

        var order = await repository.GetByIdAsync(id, cancellationToken);
        if (order is null)
            return null;

        var response = OrderResponse.FromOrder(order);
        await TrySetCacheAsync(response, cancellationToken);
        return response;
    }

    public async Task<IReadOnlyList<OrderResponse>> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var orders = await repository.ListAsync(page, pageSize, cancellationToken);
        return orders.Select(OrderResponse.FromOrder).ToList();
    }

    private async Task<OrderResponse?> TryGetCacheAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            return await cache.GetAsync(id, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Falha ao ler o pedido {OrderId} do cache; usando SQL Server", id);
            return null;
        }
    }

    private async Task TrySetCacheAsync(OrderResponse response, CancellationToken cancellationToken)
    {
        try
        {
            await cache.SetAsync(response, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Falha ao gravar o pedido {OrderId} no cache", response.Id);
        }
    }
}
