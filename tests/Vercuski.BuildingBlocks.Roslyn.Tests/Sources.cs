namespace Vercuski.BuildingBlocks.Roslyn.Tests;

/// <summary>Code in the shapes the two templates use, for the generator and analyzer tests.</summary>
internal static class Sources
{
    /// <summary>Just enough of FluentValidation for the vertical slice shape, so no package is needed.</summary>
    public const string FluentValidation = """
        namespace FluentValidation
        {
            public interface IValidator { }
            public interface IValidator<in T> : IValidator { }
            public abstract class AbstractValidator<T> : IValidator<T> { }
        }
        """;

    /// <summary>The vertical slice shape: a static class per slice with a validator, a handler and an endpoint.</summary>
    public const string VerticalSlices = """
        using System.Threading;
        using System.Threading.Tasks;
        using FluentValidation;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Routing;

        namespace Shop.Api.Common
        {
            public interface IEndpoint { void MapEndpoint(IEndpointRouteBuilder app); }
            public interface ISliceHandler { }
        }

        namespace Shop.Api.Features.Orders
        {
            using Shop.Api.Common;

            public static class PlaceOrder
            {
                public sealed record Command(string Sku, int Quantity);

                public sealed class Validator : AbstractValidator<Command> { }

                public sealed class Handler : ISliceHandler
                {
                    public Task<int> Handle(Command command, CancellationToken cancellationToken) => Task.FromResult(command.Quantity);
                }

                public sealed class Endpoint : IEndpoint
                {
                    public void MapEndpoint(IEndpointRouteBuilder app) =>
                        app.MapPost("/orders", (Command command, Handler handler, CancellationToken ct) => handler.Handle(command, ct));
                }
            }
        }

        namespace Shop.Api.Features.Customers
        {
            using Shop.Api.Common;

            public static class GetCustomer
            {
                public sealed record Query(int Id);

                public sealed class Validator : AbstractValidator<Query> { }

                public sealed class Handler : ISliceHandler { }

                public sealed class Endpoint : IEndpoint
                {
                    public void MapEndpoint(IEndpointRouteBuilder app) => app.MapGet("/customers/{id}", (int id) => id);
                }
            }
        }
        """;

    /// <summary>The registration method that replaces the template's AddSlices assembly scan.</summary>
    public const string SliceRegistration = """
        using Microsoft.Extensions.DependencyInjection;
        using Vercuski.BuildingBlocks.Generators;

        namespace Shop.Api.Common
        {
            public static partial class SliceRegistration
            {
                [RegisterImplementations(typeof(ISliceHandler), AsSelf = true)]
                [RegisterImplementations(typeof(IEndpoint), Lifetime = RegistrationLifetime.Singleton)]
                [RegisterImplementations(typeof(FluentValidation.IValidator<>))]
                public static partial IServiceCollection AddSlices(this IServiceCollection services);
            }
        }
        """;

    /// <summary>The onion shape: request and handler interfaces, a behavior, and command and query handlers.</summary>
    public const string Onion = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;

        namespace Shop.Application.Abstractions
        {
            public interface IAppRequest<out TResponse> { }
            public interface ICommandRequest<out TResponse> : IAppRequest<TResponse> { }
            public interface IQueryRequest<out TResponse> : IAppRequest<TResponse> { }

            public interface IRequestHandler<in TRequest, TResponse> where TRequest : IAppRequest<TResponse>
            {
                Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken);
            }

            public interface ICommandHandler<in TRequest, TResponse> : IRequestHandler<TRequest, TResponse> where TRequest : ICommandRequest<TResponse> { }
            public interface IQueryHandler<in TRequest, TResponse> : IRequestHandler<TRequest, TResponse> where TRequest : IQueryRequest<TResponse> { }

            public interface IPipelineBehavior<in TRequest, TResponse>
            {
                Task<TResponse> Handle(TRequest request, Func<Task<TResponse>> next, CancellationToken cancellationToken);
            }

            public interface ICommandDbContext { }
            public interface IQueryDbContext { }
        }

        namespace Shop.Application.Actions.Orders.Commands
        {
            using Shop.Application.Abstractions;

            public sealed record CreateOrderRequest(string Sku) : ICommandRequest<int>;

            internal sealed class CreateOrderHandler(ICommandDbContext db) : ICommandHandler<CreateOrderRequest, int>
            {
                public Task<int> Handle(CreateOrderRequest request, CancellationToken cancellationToken) => Task.FromResult(db is null ? 0 : 1);
            }
        }

        namespace Shop.Application.Actions.Orders.Queries
        {
            using Shop.Application.Abstractions;

            public sealed record GetOrderRequest(int Id) : IQueryRequest<string?>;

            internal sealed class GetOrderHandler(IQueryDbContext db) : IQueryHandler<GetOrderRequest, string?>
            {
                public Task<string?> Handle(GetOrderRequest request, CancellationToken cancellationToken) => Task.FromResult<string?>(db?.ToString());
            }
        }
        """;

    /// <summary>The dispatcher that replaces the template's reflection-based Sender lookup.</summary>
    public const string OnionDispatcher = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.Extensions.DependencyInjection;
        using Shop.Application.Abstractions;
        using Vercuski.BuildingBlocks.Generators;

        namespace Shop.Application
        {
            internal sealed partial class Sender(IServiceProvider services)
            {
                public Task<TResponse> Send<TResponse>(IAppRequest<TResponse> request, CancellationToken cancellationToken = default) =>
                    Dispatch(services, request, cancellationToken);

                [GenerateDispatch(typeof(IRequestHandler<,>), BehaviorType = typeof(IPipelineBehavior<,>))]
                private static partial Task<TResponse> Dispatch<TResponse>(IServiceProvider services, IAppRequest<TResponse> request, CancellationToken cancellationToken);
            }

            public static partial class HandlerRegistration
            {
                [RegisterImplementations(typeof(IRequestHandler<,>))]
                public static partial IServiceCollection AddRequestHandlers(this IServiceCollection services);
            }
        }
        """;
}
