using Microsoft.AspNetCore.Http.HttpResults;
using OrderTracking.Application.Contracts;
using OrderTracking.Application.Services;
using OrderTracking.Application.Validation;

namespace OrderTracking.Api.Endpoints;

public static class OrderEndpoints
{
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/orders").WithTags("Orders");

        group.MapPost("/", CreateOrder)
            .WithName("CreateOrder")
            .WithSummary("Recebe um pedido e o envia para a fila")
            .WithDescription("O pedido é processado de forma assíncrona pelo Worker. Retorna 202 com o status 'Pending' e o link para rastreio.");

        group.MapGet("/{id:guid}", GetOrderById)
            .WithName("GetOrderById")
            .WithSummary("Consulta um pedido (cache MongoDB -> SQL Server)");

        group.MapGet("/", ListOrders)
            .WithName("ListOrders")
            .WithSummary("Consulta a lista de pedidos no SQL Server (paginada)");

        return app;
    }

    private static async Task<Results<Accepted<OrderResponse>, ValidationProblem>> CreateOrder(
        CreateOrderRequest request,
        OrderService service,
        CancellationToken cancellationToken)
    {
        var errors = CreateOrderValidator.Validate(request);
        if (errors.Count > 0)
            return TypedResults.ValidationProblem(errors);

        var order = await service.CreateAsync(request, cancellationToken);
        return TypedResults.Accepted($"/orders/{order.Id}", order);
    }

    private static async Task<Results<Ok<OrderResponse>, NotFound>> GetOrderById(
        Guid id,
        OrderService service,
        CancellationToken cancellationToken)
    {
        var order = await service.GetByIdAsync(id, cancellationToken);
        return order is null ? TypedResults.NotFound() : TypedResults.Ok(order);
    }

    private static async Task<Ok<IReadOnlyList<OrderResponse>>> ListOrders(
        OrderService service,
        CancellationToken cancellationToken,
        int page = 1,
        int pageSize = 50)
    {
        var orders = await service.ListAsync(page, pageSize, cancellationToken);
        return TypedResults.Ok(orders);
    }
}
