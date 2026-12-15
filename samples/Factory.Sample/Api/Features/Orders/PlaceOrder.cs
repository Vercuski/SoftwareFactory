using Factory.Sample.Api.Common;
using Factory.Sample.Application.Abstractions;
using Factory.Sample.Application.Actions.Orders.Commands;
using Factory.Sample.Application.Actions.Orders.Queries;
using FluentValidation;

namespace Factory.Sample.Api.Features.Orders;

/// <summary>A vertical slice that hands its work to the onion application layer through the sender.</summary>
public static class PlaceOrder
{
    /// <summary>The order to place.</summary>
    public sealed record Command(string Sku, int Quantity);

    /// <summary>The placed order.</summary>
    public sealed record Response(int Id, string Sku, int Quantity);

    /// <summary>Validates the order.</summary>
    public sealed class Validator : AbstractValidator<Command>
    {
        /// <summary>Initializes the rules.</summary>
        public Validator()
        {
            RuleFor(command => command.Sku).NotEmpty();
            RuleFor(command => command.Quantity).GreaterThan(0);
        }
    }

    /// <summary>Places the order.</summary>
    public sealed class Handler(ISender sender) : ISliceHandler
    {
        /// <summary>Creates the order, then reads it back.</summary>
        public async Task<Response> Handle(Command command, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(command);
            var id = await sender.Send(new CreateOrderRequest(command.Sku, command.Quantity), cancellationToken).ConfigureAwait(false);
            var order = await sender.Send(new GetOrderRequest(id), cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Order {id} was not saved.");
            return new Response(order.Id, order.Sku, order.Quantity);
        }
    }

    /// <summary>POST /orders.</summary>
    public sealed class Endpoint : IEndpoint
    {
        /// <inheritdoc />
        public void MapEndpoint(IEndpointRouteBuilder app) =>
            app.MapPost("/orders", (Command command, Handler handler, CancellationToken cancellationToken) => handler.Handle(command, cancellationToken))
                .WithName(nameof(PlaceOrder))
                .WithValidation<Command>();
    }
}
