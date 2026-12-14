namespace Vercuski.BuildingBlocks.Data.MySql;

/// <summary>
/// Registers the MySQL and MariaDB provider.
/// </summary>
public static class MySqlDatabaseProviderExtensions
{
    /// <summary>
    /// Adds the MySQL and MariaDB provider under the key <c>MySQL</c>.
    /// </summary>
    /// <param name="registry">The registry to add to.</param>
    /// <returns>The same <paramref name="registry"/>, for chaining.</returns>
    public static DatabaseProviderRegistry AddMySql(this DatabaseProviderRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return registry.Add(new MySqlDatabaseProvider());
    }
}
