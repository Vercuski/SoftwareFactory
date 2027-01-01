using Factory.Core;
using Factory.Portal.Database;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Factory.Portal.Catalog;

/// <summary>
/// The templates registered in the configuration database, read again every <see cref="PortalOptions.CacheMinutes"/>
/// and after each change. When they cannot be read, the last ones that could be stay in use.
/// </summary>
/// <param name="setup">Which database to use.</param>
/// <param name="database">The database.</param>
/// <param name="options">The portal settings.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The log.</param>
public sealed partial class CurrentStyles(
    DatabaseSetup setup, IConfigurationDatabase database, IOptions<PortalOptions> options, TimeProvider time, ILogger<CurrentStyles> logger) : IDisposable
{
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim gate = new(1, 1);
    private volatile StyleCatalog catalog = StyleCatalog.Empty;
    private volatile string? problem;
    private DatabaseConnection? readFrom;
    private long readAgainAt;

    /// <summary>Gets the catalog.</summary>
    public StyleCatalog Catalog => catalog;

    /// <summary>Gets why the catalog could not be read the last time, or null.</summary>
    public string? Problem => problem;

    /// <summary>Has the next request read the database again.</summary>
    public void Expire() => Interlocked.Exchange(ref readAgainAt, 0);

    /// <summary>Reads the catalog when it is due.</summary>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>A task that completes when <see cref="Catalog"/> is up to date.</returns>
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        if (!setup.Ready || setup.Connection is not { } connection || !Due(connection))
        {
            return;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Due(connection))
            {
                return;
            }

            // Before the read, so that a change made while it runs is read by the next request.
            ReadAgainIn(TimeSpan.FromMinutes(options.Value.CacheMinutes));
            if (!ReferenceEquals(readFrom, connection))
            {
                catalog = StyleCatalog.Empty;
                readFrom = connection;
            }

            try
            {
                catalog = new StyleCatalog(await database.ReadStylesAsync(connection, cancellationToken).ConfigureAwait(false));
                problem = null;
            }
            catch (DatabaseUnavailableException exception)
            {
                LogUnreadable(exception.Message);
                problem = $"The registered templates could not be read from the database, so this list may be out of date. {exception.Message}";
                ReadAgainIn(RetryAfter);
            }
            catch (OperationCanceledException)
            {
                Expire();
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => gate.Dispose();

    private bool Due(DatabaseConnection connection) =>
        !ReferenceEquals(readFrom, connection) || time.GetUtcNow().UtcTicks >= Interlocked.Read(ref readAgainAt);

    private void ReadAgainIn(TimeSpan delay) => Interlocked.Exchange(ref readAgainAt, (time.GetUtcNow() + delay).UtcTicks);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the registered templates: {Reason}")]
    private partial void LogUnreadable(string reason);
}

/// <summary>Keeps <see cref="CurrentStyles"/> up to date, and serves it to the command and the MCP server.</summary>
public static class CurrentStylesExtensions
{
    /// <summary>
    /// Reads the catalog, when it is due, before a page or form is handled. Endpoints open to anyone (static files,
    /// the health check, sign-in) do not use it. It goes after authorization.
    /// </summary>
    /// <param name="app">The app.</param>
    /// <returns>The app builder.</returns>
    public static IApplicationBuilder UseCurrentStyles(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint() is { } endpoint && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            {
                await context.RequestServices.GetRequiredService<CurrentStyles>().RefreshAsync(context.RequestAborted).ConfigureAwait(false);
            }

            await next(context).ConfigureAwait(false);
        });

    /// <summary>
    /// Maps the catalog as JSON. It is open to anyone who reaches the portal, because the command and the MCP server
    /// cannot sign in; it names public packages and holds no settings.
    /// </summary>
    /// <param name="endpoints">The app.</param>
    /// <returns>The app.</returns>
    public static IEndpointRouteBuilder MapStyleCatalog(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(LiveStyleCatalog.PortalPath, async (DatabaseSetup setup, CurrentStyles styles, CancellationToken cancellationToken) =>
        {
            if (await setup.EnsureAsync(cancellationToken).ConfigureAwait(false))
            {
                await styles.RefreshAsync(cancellationToken).ConfigureAwait(false);
                if (styles.Problem is null || styles.Catalog.Styles.Count > 0)
                {
                    return Results.Text(styles.Catalog.ToJson(), "application/json");
                }
            }

            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }).AllowAnonymous();
        return endpoints;
    }
}
