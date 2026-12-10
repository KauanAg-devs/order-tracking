using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Driver;
using OrderTracking.Application.Abstractions;
using OrderTracking.Application.Contracts;

namespace OrderTracking.Infrastructure.Cache;

public sealed class MongoOptions
{
    public const string SectionName = "Mongo";

    public string ConnectionString { get; set; } = "mongodb://localhost:27017";
    public string Database { get; set; } = "order_tracking";
    public string Collection { get; set; } = "orders_cache";
    /// <summary>Tempo de vida das entradas no cache (índice TTL).</summary>
    public int TtlMinutes { get; set; } = 60;
}

internal sealed class OrderCacheDocument
{
    [BsonId]
    public string Id { get; set; } = string.Empty;
    public string Cliente { get; set; } = string.Empty;
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal Valor { get; set; }
    public DateTime DataPedido { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; }
}

/// <summary>Cache de pedidos no MongoDB (diferencial): leitura por Id sem tocar no SQL Server.</summary>
public sealed class MongoOrderCache : IOrderCache
{
    private readonly IMongoCollection<OrderCacheDocument> _collection;
    private readonly TimeProvider _timeProvider;

    public MongoOrderCache(IMongoClient client, IOptions<MongoOptions> options, TimeProvider timeProvider)
    {
        var o = options.Value;
        _collection = client.GetDatabase(o.Database).GetCollection<OrderCacheDocument>(o.Collection);
        _timeProvider = timeProvider;
    }

    internal IMongoCollection<OrderCacheDocument> Collection => _collection;

    public async Task<OrderResponse?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var key = id.ToString();
        var doc = await _collection.Find(d => d.Id == key).FirstOrDefaultAsync(cancellationToken);
        return doc is null
            ? null
            : new OrderResponse(Guid.Parse(doc.Id), doc.Cliente, doc.Valor, DateTime.SpecifyKind(doc.DataPedido, DateTimeKind.Utc), doc.Status);
    }

    public Task SetAsync(OrderResponse order, CancellationToken cancellationToken)
    {
        var doc = new OrderCacheDocument
        {
            Id = order.Id.ToString(),
            Cliente = order.Cliente,
            Valor = order.Valor,
            DataPedido = order.DataPedido,
            Status = order.Status,
            UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime
        };

        return _collection.ReplaceOneAsync(d => d.Id == doc.Id, doc, new ReplaceOptions { IsUpsert = true }, cancellationToken);
    }
}

/// <summary>Cria o índice TTL do cache em segundo plano (não bloqueia a subida se o MongoDB estiver fora).</summary>
public sealed class MongoIndexInitializer(
    IMongoClient client,
    IOptions<MongoOptions> options,
    ILogger<MongoIndexInitializer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        var collection = client.GetDatabase(o.Database).GetCollection<OrderCacheDocument>(o.Collection);
        var keys = Builders<OrderCacheDocument>.IndexKeys.Ascending(d => d.UpdatedAt);
        var model = new CreateIndexModel<OrderCacheDocument>(keys, new CreateIndexOptions
        {
            Name = "ttl_updatedAt",
            ExpireAfter = TimeSpan.FromMinutes(o.TtlMinutes)
        });

        for (var attempt = 1; attempt <= 10 && !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                await collection.Indexes.CreateOneAsync(model, cancellationToken: stoppingToken);
                logger.LogInformation("Índice TTL do cache MongoDB garantido ({Ttl} min)", o.TtlMinutes);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Não foi possível criar o índice TTL no MongoDB (tentativa {Attempt})", attempt);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
