using Microsoft.Extensions.Logging;
using OrderTracking.Application.Abstractions;
using OrderTracking.Application.Contracts;
using OrderTracking.Application.Diagnostics;
using OrderTracking.Domain;

namespace OrderTracking.Application.Services;

public enum ProcessingResult
{
    Persisted,
    Duplicate
}

/// <summary>
/// Processa uma mensagem consumida da fila: persiste no SQL Server de forma idempotente e atualiza o cache.
/// </summary>
public sealed class OrderMessageProcessor(
    IOrderRepository repository,
    IOrderCache cache,
    TimeProvider timeProvider,
    ILogger<OrderMessageProcessor> logger)
{
    public async Task<ProcessingResult> ProcessAsync(OrderCreatedMessage message, CancellationToken cancellationToken)
    {
        // Idempotência: a entrega da fila é "at-least-once", então a mesma mensagem pode chegar mais de uma vez.
        if (await repository.ExistsAsync(message.Id, cancellationToken))
        {
            Telemetry.OrdersDuplicated.Add(1);
            logger.LogInformation("Pedido {OrderId} já processado anteriormente; mensagem ignorada", message.Id);
            return ProcessingResult.Duplicate;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var order = Order.Create(message.Id, message.Cliente, message.Valor, message.DataPedido, now);

        await repository.AddAsync(order, cancellationToken);

        Telemetry.OrdersProcessed.Add(1);
        Telemetry.ProcessingDuration.Record((now - message.EnviadoEm).TotalMilliseconds);
        logger.LogInformation("Pedido {OrderId} persistido no SQL Server", order.Id);

        try
        {
            await cache.SetAsync(OrderResponse.FromOrder(order), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // O SQL Server é a fonte da verdade; falha no cache não deve reprocessar a mensagem.
            logger.LogWarning(ex, "Falha ao atualizar o cache do pedido {OrderId}", order.Id);
        }

        return ProcessingResult.Persisted;
    }
}
