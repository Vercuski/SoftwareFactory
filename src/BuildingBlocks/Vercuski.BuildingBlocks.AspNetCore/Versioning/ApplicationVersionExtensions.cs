using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Vercuski.BuildingBlocks.AspNetCore.Versioning;

/// <summary>
/// Registers application version reporting.
/// </summary>
public static class ApplicationVersionExtensions
{
    /// <summary>
    /// Registers the <see cref="ApplicationVersion"/> of <paramref name="applicationAssembly"/> as a
    /// singleton, and logs it when the host starts.
    /// </summary>
    /// <param name="services">The services to add to.</param>
    /// <param name="applicationAssembly">
    /// An assembly of the application itself, for example <c>typeof(Program).Assembly</c>. It is
    /// required because the entry assembly is the test runner under <c>WebApplicationFactory</c>.
    /// </param>
    /// <returns>The same <paramref name="services"/>, for chaining.</returns>
    public static IServiceCollection AddApplicationVersion(this IServiceCollection services, Assembly applicationAssembly)
    {
        services.AddSingleton(ApplicationVersion.FromAssembly(applicationAssembly));
        services.AddHostedService<ApplicationVersionLogger>();
        return services;
    }
}
