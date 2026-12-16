using System.Data.Common;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace Vercuski.BuildingBlocks.Data;

/// <summary>
/// Opens a connection of its own to each database and runs <c>SELECT 1</c>.
/// </summary>
internal sealed partial class ReadWriteDatabaseHealthCheck(
    IDbReadOnlyConnectionFactory queryConnections,
    IDbWriteConnectionFactory commandConnections,
    ReadWriteProviders providers,
    ILogger<ReadWriteDatabaseHealthCheck> logger) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var command = CanConnectAsync(commandConnections.CreateConnection, "command", cancellationToken);
        var query = CanConnectAsync(queryConnections.CreateConnection, "query", cancellationToken);
        var both = Task.WhenAll(command, query);

        try
        {
            // Not every driver honours cancellation while it opens a connection, so stop waiting when the
            // timeout elapses. Each probe still disposes its connection when it ends.
            await both.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Observe the abandoned probes' eventual failure.
            _ = both.ContinueWith(
                static task => _ = task.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }

        var commandReachable = await command;
        var queryReachable = await query;
        var data = new Dictionary<string, object>
        {
            ["commandEngine"] = providers.Command.Platform,
            ["commandDatabase"] = commandReachable ? "Reachable" : "Unreachable",
            ["queryEngine"] = providers.Query.Platform,
            ["queryDatabase"] = queryReachable ? "Reachable" : "Unreachable",
        };

        return (commandReachable, queryReachable) switch
        {
            (true, true) => HealthCheckResult.Healthy("Both databases are reachable.", data),
            (false, false) => Failed("Neither database is reachable."),
            (false, true) => Failed("The command database is not reachable."),
            (true, false) => Failed("The query database is not reachable."),
        };

        HealthCheckResult Failed(string description) => new(context.Registration.FailureStatus, description, data: data);
    }

    private async Task<bool> CanConnectAsync(Func<DbConnection> createConnection, string side, CancellationToken cancellationToken)
    {
        try
        {
            // Inside the try: drivers parse the connection string when the connection is created, and a
            // string they reject must count as unreachable (503), not fail the request (500).
            await using var connection = createConnection();
            await connection.OpenAsync(cancellationToken);
            await using var probe = connection.CreateCommand();
            probe.CommandText = "SELECT 1";
            await probe.ExecuteScalarAsync(cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogUnreachable(exception, side);
            return false;
        }
    }

    [LoggerMessage(LogLevel.Warning, "Health check could not reach the {Side} database.")]
    private partial void LogUnreachable(Exception exception, string side);
}
