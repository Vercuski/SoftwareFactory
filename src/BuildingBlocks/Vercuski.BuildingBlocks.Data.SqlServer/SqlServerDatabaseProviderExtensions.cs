namespace Vercuski.BuildingBlocks.Data.SqlServer;

/// <summary>
/// Registers the SQL Server provider.
/// </summary>
public static class SqlServerDatabaseProviderExtensions
{
    /// <summary>
    /// Adds the SQL Server provider under the key <c>MSSQL</c>.
    /// </summary>
    /// <param name="registry">The registry to add to.</param>
    /// <returns>The same <paramref name="registry"/>, for chaining.</returns>
    public static DatabaseProviderRegistry AddSqlServer(this DatabaseProviderRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        return registry.Add(new SqlServerDatabaseProvider());
    }
}
