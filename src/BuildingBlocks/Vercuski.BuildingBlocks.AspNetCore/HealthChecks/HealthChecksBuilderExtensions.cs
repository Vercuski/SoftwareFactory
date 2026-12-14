using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Vercuski.BuildingBlocks.AspNetCore.HealthChecks;

/// <summary>
/// Registers health checks by convention.
/// </summary>
public static class HealthChecksBuilderExtensions
{
    /// <summary>
    /// Registers every concrete <see cref="IHealthCheck"/> in <paramref name="assembly"/>, named after
    /// its type. Checks can take scoped dependencies.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="assembly">The assembly to scan.</param>
    /// <param name="timeout">
    /// How long each check may run before it is reported as failed. The default is 5 seconds.
    /// </param>
    /// <returns>The same <paramref name="builder"/>, for chaining.</returns>
    public static IHealthChecksBuilder AddChecksFromAssembly(
        this IHealthChecksBuilder builder, Assembly assembly, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(assembly);

        foreach (var type in assembly.GetTypes().Where(type =>
            type is { IsAbstract: false, IsGenericTypeDefinition: false } && type.IsAssignableTo(typeof(IHealthCheck))))
        {
            builder.Add(new HealthCheckRegistration(
                type.Name,
                services => (IHealthCheck)ActivatorUtilities.CreateInstance(services, type),
                failureStatus: null,
                tags: null,
                timeout: timeout ?? TimeSpan.FromSeconds(5)));
        }

        return builder;
    }
}
