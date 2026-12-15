using Factory.Sample.Application.Abstractions;
using Factory.Sample.Application.Behaviors;
using Vercuski.BuildingBlocks.Generators;

namespace Factory.Sample.Application;

/// <summary>Registers the application layer.</summary>
public static partial class DependencyInjection
{
    /// <summary>Adds the sender, every request handler and the pipeline behaviors.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<ISender, Sender>();
        services.AddSingleton<AuditLog>();

        // Behaviors are open generics, registered once for every request type.
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(AuditBehavior<,>));
        return services.AddRequestHandlers();
    }

    [RegisterImplementations(typeof(IRequestHandler<,>))]
    private static partial IServiceCollection AddRequestHandlers(this IServiceCollection services);
}
