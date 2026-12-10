namespace OrderTracking.Domain;

/// <summary>
/// Agregado de pedido. Mantém as invariantes do domínio (cliente obrigatório, valor positivo, datas em UTC).
/// </summary>
public sealed class Order
{
    public const int ClienteMaxLength = 200;

    public Guid Id { get; private set; }
    public string Cliente { get; private set; } = string.Empty;
    public decimal Valor { get; private set; }
    public DateTime DataPedido { get; private set; }
    public OrderStatus Status { get; private set; }
    public DateTime ProcessadoEm { get; private set; }

    // Usado pelo EF Core.
    private Order() { }

    public static Order Create(Guid id, string cliente, decimal valor, DateTime dataPedido, DateTime processadoEm)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("O Id do pedido é obrigatório.", nameof(id));
        if (string.IsNullOrWhiteSpace(cliente))
            throw new ArgumentException("O cliente é obrigatório.", nameof(cliente));
        if (cliente.Trim().Length > ClienteMaxLength)
            throw new ArgumentException($"O cliente deve ter no máximo {ClienteMaxLength} caracteres.", nameof(cliente));
        if (valor <= 0)
            throw new ArgumentOutOfRangeException(nameof(valor), "O valor deve ser maior que zero.");

        return new Order
        {
            Id = id,
            Cliente = cliente.Trim(),
            Valor = decimal.Round(valor, 2, MidpointRounding.AwayFromZero),
            DataPedido = ToUtc(dataPedido),
            Status = OrderStatus.Processed,
            ProcessadoEm = ToUtc(processadoEm)
        };
    }

    public static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
