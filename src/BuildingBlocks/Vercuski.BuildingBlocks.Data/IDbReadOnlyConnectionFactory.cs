using System.Data.Common;

namespace Vercuski.BuildingBlocks.Data;

/// <summary>
/// Creates connections to the read (query) database.
/// </summary>
public interface IDbReadOnlyConnectionFactory
{
    /// <summary>Creates a new, unopened connection to the query database.</summary>
    /// <returns>A new connection. The caller owns it and must dispose it.</returns>
    DbConnection CreateConnection();
}
