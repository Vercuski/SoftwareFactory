using System.Data.Common;

namespace Vercuski.BuildingBlocks.Data;

/// <summary>
/// Isolates what is specific to a database engine, so the rest of the data access code is
/// engine-agnostic. The <c>Vercuski.BuildingBlocks.Data.*</c> packages implement it for SQL Server,
/// PostgreSQL and MySQL.
/// </summary>
public interface IDatabaseProvider
{
    /// <summary>
    /// Gets the key that selects this provider in configuration, matched case-insensitively, for example
    /// <c>PostgreSQL</c>.
    /// </summary>
    string Platform { get; }

    /// <summary>
    /// Creates a new, unopened connection.
    /// </summary>
    /// <param name="connectionString">The connection string to use.</param>
    /// <returns>A new connection. The caller owns it and must dispose it.</returns>
    DbConnection CreateConnection(string connectionString);
}
