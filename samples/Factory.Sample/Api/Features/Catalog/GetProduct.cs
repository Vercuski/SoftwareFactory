using Factory.Sample.Api.Common;
using FluentValidation;

namespace Factory.Sample.Api.Features.Catalog;

/// <summary>A self-contained vertical slice: request, validator, handler and endpoint in one place.</summary>
public static class GetProduct
{
    /// <summary>The product to look up.</summary>
    public sealed record Query(string Sku);

    /// <summary>The product.</summary>
    public sealed record Response(string Sku, string Name);

    /// <summary>Validates the lookup.</summary>
    public sealed class Validator : AbstractValidator<Query>
    {
        /// <summary>Initializes the rules.</summary>
        public Validator() => RuleFor(query => query.Sku).NotEmpty().MaximumLength(16);
    }

    /// <summary>Looks the product up.</summary>
    public sealed class Handler : ISliceHandler
    {
        /// <summary>Returns the product.</summary>
        public Response Handle(Query query)
        {
            ArgumentNullException.ThrowIfNull(query);
            return new Response(query.Sku, $"Product {query.Sku}");
        }
    }

    /// <summary>GET /products/{sku}.</summary>
    public sealed class Endpoint : IEndpoint
    {
        /// <inheritdoc />
        public void MapEndpoint(IEndpointRouteBuilder app) =>
            app.MapGet("/products/{sku}", ([AsParameters] Query query, Handler handler) => handler.Handle(query))
                .WithName(nameof(GetProduct))
                .WithValidation<Query>();
    }
}
