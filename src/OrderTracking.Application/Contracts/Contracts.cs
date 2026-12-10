using OrderTracking.Domain;

namespace OrderTracking.Application.Contracts;

/// <summary>Corpo do POST /orders. Id e DataPedido são opcionais (gerados pela API quando ausentes).</summary>
public sealed record CreateOrderRequest(Guid? Id, string? Cliente, decimal Valor, DateTime? DataPedido);

/// <summary>Representação de um pedido devolvida pela API (e armazenada no cache MongoDB).</summary>
public sealed record OrderResponse(Guid Id, string Cliente, decimal Valor, DateTime DataPedido, string Status)
{
    public static OrderResponse FromOrder(Order order) =>
        new(order.Id, order.Cliente, order.Valor, order.DataPedido, order.Status.ToString());
}

/// <summary>Mensagem publicada na fila e consumida pelo Worker.</summary>
public sealed record OrderCreatedMessage(Guid Id, string Cliente, decimal Valor, DateTime DataPedido, DateTime EnviadoEm);
