using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace OrderTracking.Application.Diagnostics;

/// <summary>
/// Fonte única de traces e métricas customizadas. Exportadas via OpenTelemetry (ver ServiceDefaults).
/// </summary>
public static class Telemetry
{
    public const string Name = "OrderTracking";

    public static readonly ActivitySource ActivitySource = new(Name);
    public static readonly Meter Meter = new(Name);

    public static readonly Counter<long> OrdersReceived =
        Meter.CreateCounter<long>("orders.received", unit: "{order}", description: "Pedidos recebidos pela API e publicados na fila");

    public static readonly Counter<long> OrdersProcessed =
        Meter.CreateCounter<long>("orders.processed", unit: "{order}", description: "Pedidos consumidos e persistidos no SQL Server");

    public static readonly Counter<long> OrdersDuplicated =
        Meter.CreateCounter<long>("orders.duplicated", unit: "{order}", description: "Mensagens ignoradas por já terem sido processadas (idempotência)");

    public static readonly Counter<long> OrdersFailed =
        Meter.CreateCounter<long>("orders.failed", unit: "{order}", description: "Mensagens que falharam no processamento");

    public static readonly Counter<long> CacheHits =
        Meter.CreateCounter<long>("orders.cache.hits", unit: "{hit}", description: "Consultas atendidas pelo cache MongoDB");

    public static readonly Counter<long> CacheMisses =
        Meter.CreateCounter<long>("orders.cache.misses", unit: "{miss}", description: "Consultas que precisaram ir ao SQL Server");

    public static readonly Histogram<double> ProcessingDuration =
        Meter.CreateHistogram<double>("orders.processing.duration", unit: "ms", description: "Tempo entre o envio do pedido e sua persistência");
}
