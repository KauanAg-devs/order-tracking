using OrderTracking.Application.Contracts;
using OrderTracking.Application.Validation;
using OrderTracking.Domain;

namespace OrderTracking.Tests.Unit;

public class OrderTests
{
    [Fact]
    public void Create_ValidData_ReturnsProcessedOrderWithUtcDates()
    {
        var order = Order.Create(Guid.NewGuid(), "  Maria  ", 10.555m, new DateTime(2026, 12, 10, 10, 0, 0), DateTime.UtcNow);

        Assert.Equal("Maria", order.Cliente);
        Assert.Equal(10.56m, order.Valor);
        Assert.Equal(OrderStatus.Processed, order.Status);
        Assert.Equal(DateTimeKind.Utc, order.DataPedido.Kind);
    }

    [Theory]
    [InlineData("", 10)]
    [InlineData("Maria", 0)]
    [InlineData("Maria", -1)]
    public void Create_InvalidData_Throws(string cliente, decimal valor)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            Order.Create(Guid.NewGuid(), cliente, valor, DateTime.UtcNow, DateTime.UtcNow));
    }

    [Fact]
    public void Create_EmptyId_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            Order.Create(Guid.Empty, "Maria", 10, DateTime.UtcNow, DateTime.UtcNow));
    }
}

public class CreateOrderValidatorTests
{
    [Fact]
    public void Validate_ValidRequest_ReturnsNoErrors()
    {
        var errors = CreateOrderValidator.Validate(new CreateOrderRequest(null, "Maria", 100m, DateTime.UtcNow));
        Assert.Empty(errors);
    }

    [Fact]
    public void Validate_InvalidRequest_ReturnsErrorPerField()
    {
        var errors = CreateOrderValidator.Validate(new CreateOrderRequest(Guid.Empty, " ", 0m, new DateTime(1990, 1, 1)));

        Assert.Contains("Id", errors.Keys);
        Assert.Contains("Cliente", errors.Keys);
        Assert.Contains("Valor", errors.Keys);
        Assert.Contains("DataPedido", errors.Keys);
    }

    [Fact]
    public void Validate_ClienteTooLong_ReturnsError()
    {
        var errors = CreateOrderValidator.Validate(new CreateOrderRequest(null, new string('a', 201), 1m, null));
        Assert.Contains("Cliente", errors.Keys);
    }

    [Fact]
    public void Validate_NullRequest_ReturnsError()
    {
        Assert.NotEmpty(CreateOrderValidator.Validate(null));
    }
}
