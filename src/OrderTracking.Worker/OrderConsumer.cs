using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OrderTracking.Application.Contracts;
using OrderTracking.Application.Diagnostics;
using OrderTracking.Application.Services;
using OrderTracking.Infrastructure.Messaging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace OrderTracking.Worker;

/// <summary>
/// Consumidor da fila de pedidos.
/// - ack manual somente após persistir no SQL Server (garantia at-least-once);
/// - processamento idempotente (ver OrderMessageProcessor);
/// - mensagens inválidas ou que falham pela 2ª vez vão para a dead-letter queue (orders.dlq);
/// - continua o trace distribuído iniciado na API (header W3C traceparent);
/// - reconecta automaticamente se o RabbitMQ cair.
/// </summary>
public sealed class OrderConsumer(
    RabbitMqConnectionProvider connectionProvider,
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> options,
    ILogger<OrderConsumer> logger) : BackgroundService
{
    private readonly RabbitMqOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeUntilChannelClosesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Falha na conexão com o RabbitMQ; reconectando em 5s");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task ConsumeUntilChannelClosesAsync(CancellationToken stoppingToken)
    {
        var connection = await connectionProvider.GetConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await RabbitMqTopology.DeclareAsync(channel, _options, stoppingToken);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: _options.PrefetchCount, global: false, cancellationToken: stoppingToken);

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        channel.ChannelShutdownAsync += (_, args) =>
        {
            logger.LogWarning("Canal do RabbitMQ encerrado: {Reason}", args.ReplyText);
            closed.TrySetResult();
            return Task.CompletedTask;
        };

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, ea) => HandleMessageAsync(channel, ea, stoppingToken);

        await channel.BasicConsumeAsync(queue: _options.QueueName, autoAck: false, consumer: consumer, cancellationToken: stoppingToken);
        logger.LogInformation("Consumindo a fila {Queue}", _options.QueueName);

        await using (stoppingToken.Register(() => closed.TrySetCanceled(stoppingToken)))
        {
            await closed.Task;
        }
    }

    private async Task HandleMessageAsync(IChannel channel, BasicDeliverEventArgs ea, CancellationToken stoppingToken)
    {
        using var activity = Telemetry.ActivitySource.StartActivity(
            $"{_options.QueueName} process",
            ActivityKind.Consumer,
            ExtractParentContext(ea.BasicProperties));
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", _options.QueueName);
        activity?.SetTag("messaging.message.id", ea.BasicProperties.MessageId);

        OrderCreatedMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<OrderCreatedMessage>(ea.Body.Span, MessagingDefaults.JsonOptions);
        }
        catch (JsonException ex)
        {
            message = null;
            logger.LogError(ex, "Mensagem {MessageId} com JSON inválido", ea.BasicProperties.MessageId);
        }

        if (message is null || message.Id == Guid.Empty)
        {
            // Mensagem "venenosa": não adianta reprocessar -> dead-letter queue.
            Telemetry.OrdersFailed.Add(1);
            activity?.SetStatus(ActivityStatusCode.Error, "Mensagem inválida");
            await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            return;
        }

        using var logScope = logger.BeginScope(new Dictionary<string, object> { ["OrderId"] = message.Id });

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var processor = scope.ServiceProvider.GetRequiredService<OrderMessageProcessor>();

            var result = await processor.ProcessAsync(message, stoppingToken);
            activity?.SetTag("order.processing.result", result.ToString());

            await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            Telemetry.OrdersFailed.Add(1);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);

            // 1ª falha: devolve para a fila (falha transitória). 2ª falha: dead-letter queue.
            var requeue = !ea.Redelivered;
            logger.LogError(ex, "Erro ao processar o pedido {OrderId}; requeue={Requeue}", message.Id, requeue);
            await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: requeue, cancellationToken: CancellationToken.None);
        }
    }

    private static ActivityContext ExtractParentContext(IReadOnlyBasicProperties properties)
    {
        var headers = properties.Headers;
        if (headers is null)
            return default;

        var traceParent = ReadHeader(headers, MessagingDefaults.TraceParentHeader);
        if (traceParent is null)
            return default;

        var traceState = ReadHeader(headers, MessagingDefaults.TraceStateHeader);
        return ActivityContext.TryParse(traceParent, traceState, out var context) ? context : default;
    }

    private static string? ReadHeader(IDictionary<string, object?> headers, string key) =>
        headers.TryGetValue(key, out var value) switch
        {
            true when value is byte[] bytes => Encoding.UTF8.GetString(bytes),
            true when value is string text => text,
            _ => null
        };
}
