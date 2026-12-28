using Factory.Core;
using Factory.Portal.GitHub;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Factory.Portal.Catalog;

/// <summary>
/// The style catalog as it is in the factory's repository, read again every <see cref="PortalOptions.CacheMinutes"/>.
/// When it cannot be read, the last one that could be stays in use, and before that the one built into the portal.
/// </summary>
/// <param name="options">The portal settings.</param>
/// <param name="time">The clock.</param>
/// <param name="logger">The log.</param>
public sealed partial class CurrentStyles(IOptions<PortalOptions> options, TimeProvider time, ILogger<CurrentStyles> logger) : IDisposable
{
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);

    private readonly SemaphoreSlim gate = new(1, 1);
    private volatile StyleCatalog catalog = StyleCatalog.Load();
    private volatile string? problem;
    private long readAgainAt;

    /// <summary>Gets the catalog.</summary>
    public StyleCatalog Catalog => catalog;

    /// <summary>Gets why the repository's catalog could not be read the last time, or null.</summary>
    public string? Problem => problem;

    /// <summary>Has the next request read the repository again.</summary>
    public void Expire() => Interlocked.Exchange(ref readAgainAt, 0);

    /// <summary>Reads the repository's catalog when it is due.</summary>
    /// <param name="github">The GitHub API, called as the current user.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>A task that completes when <see cref="Catalog"/> is up to date.</returns>
    public async Task RefreshAsync(GitHubClient github, CancellationToken cancellationToken)
    {
        if (!options.Value.LiveTemplates || !Due())
        {
            return;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Due())
            {
                return;
            }

            string repository = options.Value.FactoryRepository;
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ReadTimeout);
            try
            {
                string json = await github.GetFileAsync(repository, LiveStyleCatalog.RepositoryPath, timeout.Token).ConfigureAwait(false)
                    ?? throw new FormatException($"{repository} has no {LiveStyleCatalog.RepositoryPath}.");
                catalog = StyleCatalog.Parse(json);
                problem = null;
                ReadAgainIn(TimeSpan.FromMinutes(options.Value.CacheMinutes));
            }
            catch (Exception exception) when (exception is GitHubApiException or HttpRequestException or FormatException
                || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                LogUnreadable(repository, exception.Message);
                problem = $"The current templates could not be read from {repository}, so this list may be out of date. {exception.Message}";
                ReadAgainIn(RetryAfter);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <inheritdoc/>
    public void Dispose() => gate.Dispose();

    private bool Due() => time.GetUtcNow().UtcTicks >= Interlocked.Read(ref readAgainAt);

    private void ReadAgainIn(TimeSpan delay) => Interlocked.Exchange(ref readAgainAt, (time.GetUtcNow() + delay).UtcTicks);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the template catalog from {Repository}: {Reason}")]
    private partial void LogUnreadable(string repository, string reason);
}

/// <summary>Keeps <see cref="CurrentStyles"/> up to date.</summary>
public static class CurrentStylesMiddleware
{
    /// <summary>
    /// Reads the catalog, when it is due, before a page or form is handled. Endpoints open to anyone (static files,
    /// the health check, sign-in) do not use it. It goes after authorization, so visitors cause no requests to GitHub.
    /// </summary>
    /// <param name="app">The app.</param>
    /// <returns>The app builder.</returns>
    public static IApplicationBuilder UseCurrentStyles(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint() is { } endpoint && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            {
                await context.RequestServices.GetRequiredService<CurrentStyles>()
                    .RefreshAsync(context.RequestServices.GetRequiredService<GitHubClient>(), context.RequestAborted).ConfigureAwait(false);
            }

            await next(context).ConfigureAwait(false);
        });
}
