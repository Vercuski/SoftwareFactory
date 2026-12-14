using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Vercuski.BuildingBlocks.Data;

/// <summary>
/// Registers separate read and write database connections.
/// </summary>
public static class ReadWriteDatabaseExtensions
{
    /// <summary>
    /// Registers <see cref="IDbReadOnlyConnectionFactory"/>, <see cref="IDbWriteConnectionFactory"/> and
    /// <see cref="ConnectionStringOptions"/>. A missing connection string stops the host when it starts.
    /// </summary>
    /// <param name="services">The services to add to.</param>
    /// <param name="configuration">The application configuration, with a <c>ConnectionStrings</c> section.</param>
    /// <param name="queryProvider">The engine of the read database.</param>
    /// <param name="commandProvider">The engine of the write database, or <see langword="null"/> to use <paramref name="queryProvider"/>.</param>
    /// <returns>The same <paramref name="services"/>, for chaining.</returns>
    public static IServiceCollection AddReadWriteDatabase(
        this IServiceCollection services,
        IConfiguration configuration,
        IDatabaseProvider queryProvider,
        IDatabaseProvider? commandProvider = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(queryProvider);

        services.AddOptions<ConnectionStringOptions>()
            .Bind(configuration.GetSection(ConnectionStringOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton(new ReadWriteProviders(queryProvider, commandProvider ?? queryProvider));
        services.AddSingleton<IDbReadOnlyConnectionFactory, DbReadOnlyConnectionFactory>();
        services.AddSingleton<IDbWriteConnectionFactory, DbWriteConnectionFactory>();
        return services;
    }

    /// <summary>
    /// Adds a health check that is healthy only when both databases answer. Connection errors are
    /// logged, not reported, because they can reveal server names. Register the databases first, with the
    /// <see cref="IServiceCollection"/> method of the same name.
    /// </summary>
    /// <param name="builder">The health checks builder.</param>
    /// <param name="name">The name of the check.</param>
    /// <param name="timeout">How long the check may run; 5 seconds by default.</param>
    /// <returns>The same <paramref name="builder"/>, for chaining.</returns>
    public static IHealthChecksBuilder AddReadWriteDatabase(
        this IHealthChecksBuilder builder, string name = "Database", TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        return builder.Add(new HealthCheckRegistration(
            name,
            services => ActivatorUtilities.CreateInstance<ReadWriteDatabaseHealthCheck>(services),
            failureStatus: null,
            tags: null,
            timeout: timeout ?? TimeSpan.FromSeconds(5)));
    }
}
