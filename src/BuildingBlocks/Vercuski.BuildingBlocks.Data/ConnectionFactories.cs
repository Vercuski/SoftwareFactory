using System.Data.Common;
using Microsoft.Extensions.Options;

namespace Vercuski.BuildingBlocks.Data;

/// <summary>The providers chosen for each side; they can be the same.</summary>
internal sealed record ReadWriteProviders(IDatabaseProvider Query, IDatabaseProvider Command);

internal sealed class DbReadOnlyConnectionFactory(
    IOptions<ConnectionStringOptions> options, ReadWriteProviders providers) : IDbReadOnlyConnectionFactory
{
    public DbConnection CreateConnection() => providers.Query.CreateConnection(options.Value.QueryDbConnection);
}

internal sealed class DbWriteConnectionFactory(
    IOptions<ConnectionStringOptions> options, ReadWriteProviders providers) : IDbWriteConnectionFactory
{
    public DbConnection CreateConnection() => providers.Command.CreateConnection(options.Value.CommandDbConnection);
}
