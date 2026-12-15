using Factory.Sample.Application.Abstractions;

namespace Factory.Sample.Application.Actions.Orders.Commands;

/// <summary>Creates an order and returns its id.</summary>
public sealed record CreateOrderRequest(string Sku, int Quantity) : ICommandRequest<int>;

internal sealed class CreateOrderHandler(ICommandDbContext db) : ICommandHandler<CreateOrderRequest, int>
{
    public Task<int> Handle(CreateOrderRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(db.Add(request.Sku, request.Quantity));
}
