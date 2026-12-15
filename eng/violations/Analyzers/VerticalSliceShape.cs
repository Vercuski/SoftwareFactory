// Each line marked "expect" must report that diagnostic, and no other line may report one.
namespace Violations.Domain
{
    public sealed class Product
    {
        public Violations.Api.Common.Clock? Clock { get; set; }                         // expect VBB1001
        public Microsoft.AspNetCore.Http.HttpContext? Context { get; set; }              // expect VBB1002
    }
}

namespace Violations.Api.Common
{
    public interface IEndpoint { void MapEndpoint(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder app); }
    public interface ISliceHandler { }
    public sealed class Clock { }

    public sealed class HealthEndpoint : IEndpoint                                       // expect VBB1005
    {
        public void MapEndpoint(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder app) { }
    }
}

namespace Violations.Api.Features.Catalog
{
    public static class GetProduct
    {
        public sealed record Query(string Sku);
    }
}

namespace Violations.Api.Features.Orders
{
    using Violations.Api.Common;

    public static class PlaceOrder
    {
        public sealed record Command(string Sku);

        public static object Lookup(string sku) => new Catalog.GetProduct.Query(sku);    // expect VBB1003

        public class Endpoint : IEndpoint                                                // expect VBB1004
        {
            public void MapEndpoint(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder app) { }
        }

        public sealed class Worker : ISliceHandler { }                                   // expect VBB1006
    }
}
