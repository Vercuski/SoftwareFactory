using System.Data.Common;

namespace Vercuski.BuildingBlocks.Data;

/// <summary>
/// Creates connections to the write (command) database.
/// </summary>
public interface IDbWriteConnectionFactory
{
    /// <summary>Creates a new, unopened connection to the command database.</summary>
    /// <returns>A new connection. The caller owns it and must dispose it.</returns>
    DbConnection CreateConnection();
}
