using System.Data.Common;
using Npgsql;

namespace Vercuski.BuildingBlocks.Data.PostgreSql;

/// <summary>
/// <see cref="IDatabaseProvider"/> for PostgreSQL, built on Npgsql.
/// </summary>
public sealed class PostgreSqlDatabaseProvider : IDatabaseProvider
{
    /// <summary>The platform key that selects this provider.</summary>
    public const string PlatformKey = "PostgreSQL";

    /// <inheritdoc />
    public string Platform => PlatformKey;

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString) => new NpgsqlConnection(connectionString);
}
