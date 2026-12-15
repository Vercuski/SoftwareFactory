using Factory.Sample.Application.Abstractions;
using Factory.Sample.Domain;

namespace Factory.Sample.Application.Actions.Orders.Queries;

/// <summary>Finds an order by id.</summary>
public sealed record GetOrderRequest(int Id) : IQueryRequest<Order?>;

internal sealed class GetOrderHandler(IQueryDbContext db) : IQueryHandler<GetOrderRequest, Order?>
{
    public Task<Order?> Handle(GetOrderRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(db.Find(request.Id));
}
