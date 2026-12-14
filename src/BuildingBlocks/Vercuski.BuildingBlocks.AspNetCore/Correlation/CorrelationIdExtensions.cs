using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Vercuski.BuildingBlocks.AspNetCore.Correlation;

/// <summary>
/// Registers correlation ID support.
/// </summary>
public static class CorrelationIdExtensions
{
    /// <summary>
    /// Registers <see cref="CorrelationIdAccessor"/>. Worker services need only this; web applications
    /// also call <see cref="UseCorrelationId"/>.
    /// </summary>
    /// <param name="services">The services to add to.</param>
    /// <returns>The same <paramref name="services"/>, for chaining.</returns>
    public static IServiceCollection AddCorrelationId(this IServiceCollection services)
    {
        services.TryAddSingleton<CorrelationIdAccessor>();
        return services;
    }

    /// <summary>
    /// Adds <see cref="CorrelationIdMiddleware"/> to the pipeline. Call it first, before
    /// <c>UseExceptionHandler()</c>.
    /// </summary>
    /// <param name="app">The application to configure.</param>
    /// <returns>The same <paramref name="app"/>, for chaining.</returns>
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app) =>
        app.UseMiddleware<CorrelationIdMiddleware>();
}
