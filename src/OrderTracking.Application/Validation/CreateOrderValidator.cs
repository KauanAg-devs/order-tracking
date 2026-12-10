using OrderTracking.Application.Contracts;
using OrderTracking.Domain;

namespace OrderTracking.Application.Validation;

public static class CreateOrderValidator
{
    /// <summary>Valida o pedido. Retorna um dicionário vazio quando válido (formato compatível com ValidationProblem).</summary>
    public static Dictionary<string, string[]> Validate(CreateOrderRequest? request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request is null)
        {
            errors["body"] = ["O corpo da requisição é obrigatório."];
            return errors;
        }

        if (request.Id is { } id && id == Guid.Empty)
            errors[nameof(request.Id)] = ["O Id, quando informado, não pode ser vazio."];

        if (string.IsNullOrWhiteSpace(request.Cliente))
            errors[nameof(request.Cliente)] = ["O cliente é obrigatório."];
        else if (request.Cliente.Trim().Length > Order.ClienteMaxLength)
            errors[nameof(request.Cliente)] = [$"O cliente deve ter no máximo {Order.ClienteMaxLength} caracteres."];

        if (request.Valor <= 0)
            errors[nameof(request.Valor)] = ["O valor deve ser maior que zero."];
        else if (request.Valor > 9_999_999_999_999_999.99m)
            errors[nameof(request.Valor)] = ["O valor excede o limite permitido."];

        if (request.DataPedido is { } data && data.Year < 2000)
            errors[nameof(request.DataPedido)] = ["A data do pedido é inválida."];

        return errors;
    }
}
