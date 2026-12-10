using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Http;

namespace OrderTracking.Web.Services;

public sealed record OrderDto(Guid Id, string Cliente, decimal Valor, DateTime DataPedido, string Status)
{
    public bool IsPending => string.Equals(Status, "Pending", StringComparison.OrdinalIgnoreCase);

    public string StatusLabel => IsPending ? "Na fila" : "Processado";
}

public sealed class CreateOrderModel
{
    [Required(ErrorMessage = "Informe o cliente.")]
    [StringLength(200, ErrorMessage = "O cliente deve ter no máximo 200 caracteres.")]
    public string? Cliente { get; set; }

    [Range(0.01, 9999999999999999.99, ErrorMessage = "O valor deve ser maior que zero.")]
    public decimal Valor { get; set; }

    [Required(ErrorMessage = "Informe a data do pedido.")]
    public DateTime? DataPedido { get; set; } = DateTime.Now;
}

public sealed record CreateOrderResult(OrderDto? Order, IDictionary<string, string[]> Errors)
{
    public bool Succeeded => Order is not null;
}

/// <summary>Cliente HTTP tipado para a API de pedidos.</summary>
public sealed class OrdersApiClient(HttpClient http)
{
    public async Task<IReadOnlyList<OrderDto>> ListAsync(int page = 1, int pageSize = 50, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<OrderDto>>($"orders?page={page}&pageSize={pageSize}", cancellationToken) ?? [];

    public async Task<OrderDto?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync($"orders/{id}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<OrderDto>(cancellationToken);
    }

    public async Task<CreateOrderResult> CreateAsync(CreateOrderModel model, CancellationToken cancellationToken = default)
    {
        var payload = new
        {
            cliente = model.Cliente,
            valor = model.Valor,
            // A data é escolhida no fuso do usuário; enviamos em UTC.
            dataPedido = model.DataPedido?.ToUniversalTime()
        };

        using var response = await http.PostAsJsonAsync("orders", payload, cancellationToken);

        if (response.IsSuccessStatusCode)
        {
            var order = await response.Content.ReadFromJsonAsync<OrderDto>(cancellationToken);
            return new CreateOrderResult(order, new Dictionary<string, string[]>());
        }

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(cancellationToken);
            return new CreateOrderResult(null, problem?.Errors ?? new Dictionary<string, string[]>());
        }

        response.EnsureSuccessStatusCode();
        return new CreateOrderResult(null, new Dictionary<string, string[]>());
    }
}
