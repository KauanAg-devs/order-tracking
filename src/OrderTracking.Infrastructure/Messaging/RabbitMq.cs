using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OrderTracking.Application.Abstractions;
using OrderTracking.Application.Contracts;
using OrderTracking.Application.Diagnostics;
using OrderTracking.Application.Exceptions;
using RabbitMQ.Client;

namespace OrderTracking.Infrastructure.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string HostName { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = "guest";
    public string Password { get; set; } = "guest";
    public string VirtualHost { get; set; } = "/";
    public string QueueName { get; set; } = "orders";
    public ushort PrefetchCount { get; set; } = 10;
    public string ClientName { get; set; } = "order-tracking";

    public string DeadLetterQueueName => QueueName + ".dlq";
}

public static class MessagingDefaults
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public const string TraceParentHeader = "traceparent";
    public const string TraceStateHeader = "tracestate";
}

/// <summary>Declara a fila principal (durável) e sua dead-letter queue.</summary>
public static class RabbitMqTopology
{
    public static async Task DeclareAsync(IChannel channel, RabbitMqOptions options, CancellationToken cancellationToken)
    {
        await channel.QueueDeclareAsync(
            queue: options.DeadLetterQueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);

        var arguments = new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = string.Empty,
            ["x-dead-letter-routing-key"] = options.DeadLetterQueueName
        };

        await channel.QueueDeclareAsync(
            queue: options.QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: arguments,
            cancellationToken: cancellationToken);
    }
}

/// <summary>Mantém uma única conexão por processo (conexões AMQP são caras; canais são baratos).</summary>
public sealed class RabbitMqConnectionProvider : IAsyncDisposable
{
    private readonly ConnectionFactory _factory;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public RabbitMqConnectionProvider(IOptions<RabbitMqOptions> options)
    {
        var o = options.Value;
        _factory = new ConnectionFactory
        {
            HostName = o.HostName,
            Port = o.Port,
            UserName = o.UserName,
            Password = o.Password,
            VirtualHost = o.VirtualHost,
            ClientProvidedName = o.ClientName,
            // A reconexão é tratada explicitamente (publisher recria a conexão; consumer reinicia o loop).
            AutomaticRecoveryEnabled = false
        };
    }

    public bool IsConnected => _connection?.IsOpen == true;

    public async Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true } current)
            return current;

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true } existing)
                return existing;

            if (_connection is not null)
                await _connection.DisposeAsync();

            _connection = await _factory.CreateConnectionAsync(cancellationToken);
            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
            await _connection.DisposeAsync();
        _lock.Dispose();
    }
}

/// <summary>Publica pedidos na fila com mensagens persistentes, publisher confirms e propagação de trace (W3C).</summary>
public sealed class RabbitMqOrderPublisher(RabbitMqConnectionProvider connectionProvider, IOptions<RabbitMqOptions> options) : IOrderPublisher
{
    private readonly RabbitMqOptions _options = options.Value;
    private volatile bool _topologyDeclared;

    public async Task PublishAsync(OrderCreatedMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await PublishCoreAsync(message, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Qualquer falha aqui significa que o pedido NÃO foi enfileirado: traduz para uma exceção de aplicação.
            throw new MessagingUnavailableException("Não foi possível enviar o pedido para a fila. Tente novamente.", ex);
        }
    }

    private async Task PublishCoreAsync(OrderCreatedMessage message, CancellationToken cancellationToken)
    {
        var connection = await connectionProvider.GetConnectionAsync(cancellationToken);

        var channelOptions = new CreateChannelOptions(
            publisherConfirmationsEnabled: true,
            publisherConfirmationTrackingEnabled: true);
        await using var channel = await connection.CreateChannelAsync(channelOptions, cancellationToken);

        if (!_topologyDeclared)
        {
            await RabbitMqTopology.DeclareAsync(channel, _options, cancellationToken);
            _topologyDeclared = true;
        }

        using var activity = Telemetry.ActivitySource.StartActivity($"{_options.QueueName} publish", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", _options.QueueName);
        activity?.SetTag("messaging.message.id", message.Id);

        var properties = new BasicProperties
        {
            Persistent = true,
            ContentType = "application/json",
            MessageId = message.Id.ToString(),
            Type = nameof(OrderCreatedMessage),
            Timestamp = new AmqpTimestamp(new DateTimeOffset(message.EnviadoEm).ToUnixTimeSeconds()),
            Headers = new Dictionary<string, object?>()
        };

        var traceSource = activity ?? Activity.Current;
        if (traceSource?.Id is { } traceParent)
        {
            properties.Headers[MessagingDefaults.TraceParentHeader] = Encoding.UTF8.GetBytes(traceParent);
            if (!string.IsNullOrEmpty(traceSource.TraceStateString))
                properties.Headers[MessagingDefaults.TraceStateHeader] = Encoding.UTF8.GetBytes(traceSource.TraceStateString);
        }

        var body = JsonSerializer.SerializeToUtf8Bytes(message, MessagingDefaults.JsonOptions);

        await channel.BasicPublishAsync(
            exchange: string.Empty,
            routingKey: _options.QueueName,
            mandatory: true,
            basicProperties: properties,
            body: body,
            cancellationToken: cancellationToken);
    }
}
