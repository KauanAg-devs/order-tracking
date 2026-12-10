namespace OrderTracking.Domain;

/// <summary>
/// Ciclo de vida de um pedido.
/// Pending   -> recebido pela API e publicado na fila, ainda não persistido no SQL Server.
/// Processed -> consumido da fila e persistido no SQL Server.
/// </summary>
public enum OrderStatus
{
    Pending = 0,
    Processed = 1
}
