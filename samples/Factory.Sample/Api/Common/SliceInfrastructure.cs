using FluentValidation;
using Vercuski.BuildingBlocks.Generators;

namespace Factory.Sample.Api.Common;

/// <summary>A slice's HTTP endpoint.</summary>
public interface IEndpoint
{
    /// <summary>Maps the endpoint.</summary>
    void MapEndpoint(IEndpointRouteBuilder app);
}

/// <summary>Marks a slice's handler, which is registered as itself.</summary>
public interface ISliceHandler;

/// <summary>
/// Registers and maps the slices. The template does this by scanning the assembly with reflection at startup;
/// here the generator writes the registrations at compile time, so a new slice is picked up when it compiles.
/// </summary>
public static partial class SliceInfrastructure
{
    /// <summary>Adds every slice's handler, endpoint and validator.</summary>
    [RegisterImplementations(typeof(ISliceHandler), AsSelf = true)]
    [RegisterImplementations(typeof(IEndpoint), Lifetime = RegistrationLifetime.Singleton)]
    [RegisterImplementations(typeof(IValidator<>))]
    public static partial IServiceCollection AddSlices(this IServiceCollection services);

    /// <summary>Maps every registered endpoint.</summary>
    public static IEndpointRouteBuilder MapSlices(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        foreach (var endpoint in app.ServiceProvider.GetServices<IEndpoint>())
        {
            endpoint.MapEndpoint(app);
        }

        return app;
    }

    /// <summary>Validates the <typeparamref name="TRequest"/> argument before the handler runs.</summary>
    public static RouteHandlerBuilder WithValidation<TRequest>(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
        {
            var validator = context.HttpContext.RequestServices.GetService<IValidator<TRequest>>();
            var request = context.Arguments.OfType<TRequest>().FirstOrDefault();
            if (validator is not null && request is not null)
            {
                var result = await validator.ValidateAsync(request, context.HttpContext.RequestAborted).ConfigureAwait(false);
                if (!result.IsValid)
                {
                    return Results.ValidationProblem(result.ToDictionary());
                }
            }

            return await next(context).ConfigureAwait(false);
        });
}
