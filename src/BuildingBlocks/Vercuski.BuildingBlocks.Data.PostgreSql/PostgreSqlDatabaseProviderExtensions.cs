namespace Vercuski.BuildingBlocks.Data.PostgreSql;

/// <summary>
/// Registers the PostgreSQL provider.
/// </summary>
public static class PostgreSqlDatabaseProviderExtensions
{
    /// <summary>
    /// Adds the PostgreSQL provider under the key <c>PostgreSQL</c>.
    /// </summary>
    /// <param name="registry">The registry to add to.</param>
    /// <returns>The same <paramref name="registry"/>, for chaining.</returns>
    public static DatabaseProviderRegistry AddPostgreSql(this DatabaseProviderRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return registry.Add(new PostgreSqlDatabaseProvider());
    }
}
