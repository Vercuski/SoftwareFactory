using System.Data.Common;
using MySqlConnector;

namespace Vercuski.BuildingBlocks.Data.MySql;

/// <summary>
/// <see cref="IDatabaseProvider"/> for MySQL and MariaDB, built on MySqlConnector.
/// </summary>
public sealed class MySqlDatabaseProvider : IDatabaseProvider
{
    /// <summary>The platform key that selects this provider.</summary>
    public const string PlatformKey = "MySQL";

    /// <inheritdoc />
    public string Platform => PlatformKey;

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString) => new MySqlConnection(connectionString);
}
