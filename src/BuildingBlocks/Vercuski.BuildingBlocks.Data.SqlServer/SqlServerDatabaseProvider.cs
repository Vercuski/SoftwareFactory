using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace Vercuski.BuildingBlocks.Data.SqlServer;

/// <summary>
/// <see cref="IDatabaseProvider"/> for SQL Server, built on Microsoft.Data.SqlClient.
/// </summary>
public sealed class SqlServerDatabaseProvider : IDatabaseProvider
{
    /// <summary>The platform key that selects this provider.</summary>
    public const string PlatformKey = "MSSQL";

    /// <inheritdoc />
    public string Platform => PlatformKey;

    /// <inheritdoc />
    public DbConnection CreateConnection(string connectionString) => new SqlConnection(connectionString);
}
