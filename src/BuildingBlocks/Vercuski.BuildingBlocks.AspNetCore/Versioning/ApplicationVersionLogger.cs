using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Vercuski.BuildingBlocks.AspNetCore.Versioning;

/// <summary>
/// Logs the application's name, version and environment once, when the host starts.
/// </summary>
internal sealed partial class ApplicationVersionLogger(
    ILogger<ApplicationVersionLogger> logger,
    IHostEnvironment environment,
    ApplicationVersion version) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        LogStarting(environment.ApplicationName, version.SemanticVersion, version.InformationalVersion, environment.EnvironmentName);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(LogLevel.Information, "Starting {ApplicationName} {Version} ({InformationalVersion}) in {EnvironmentName}")]
    private partial void LogStarting(string applicationName, string version, string informationalVersion, string environmentName);
}
