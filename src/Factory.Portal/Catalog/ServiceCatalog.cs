using Factory.Core;
using Factory.Portal.GitHub;
using Factory.Portal.Scorecards;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Factory.Portal.Catalog;

/// <summary>A repository with a <c>catalog-info.yaml</c>.</summary>
/// <param name="Repository">The repository.</param>
/// <param name="Info">The component it describes, or null when the file could not be read.</param>
/// <param name="Error">Why the file could not be read, or null.</param>
public sealed record CatalogEntry(GitHubRepository Repository, CatalogInfo? Info, string? Error);

/// <summary>The services in the configured GitHub account, as read at one time.</summary>
/// <param name="Owner">The account.</param>
/// <param name="Services">The repositories with a <c>catalog-info.yaml</c>.</param>
/// <param name="OtherRepositories">The repositories without one.</param>
/// <param name="ReadAt">When GitHub was read.</param>
public sealed record CatalogSnapshot(
    string Owner,
    IReadOnlyList<CatalogEntry> Services,
    IReadOnlyList<GitHubRepository> OtherRepositories,
    DateTimeOffset ReadAt);

/// <summary>A service, with its scorecard.</summary>
/// <param name="Facts">What was read from the repository.</param>
/// <param name="Checks">The scorecard.</param>
/// <param name="ReadAt">When GitHub was read.</param>
public sealed record ServiceDetails(ServiceFacts Facts, IReadOnlyList<CheckResult> Checks, DateTimeOffset ReadAt);

/// <summary>
/// Finds the services in the configured GitHub account and reads what their scorecards need. GitHub's answers are
/// cached for <see cref="PortalOptions.CacheMinutes"/>, because without a token GitHub allows 60 requests an hour.
/// </summary>
/// <param name="github">The GitHub API.</param>
/// <param name="access">Who GitHub is called as.</param>
/// <param name="cache">The cache.</param>
/// <param name="styles">The factory's style catalog.</param>
/// <param name="options">The portal settings.</param>
/// <param name="time">The clock.</param>
public sealed class ServiceCatalog(
    GitHubClient github,
    GitHubAccess access,
    IMemoryCache cache,
    StyleCatalog styles,
    IOptions<PortalOptions> options,
    TimeProvider time)
{
    // Archived repositories are left out; reading each repository's catalog-info.yaml is one request.
    private const int ParallelRequests = 8;

    // A service page takes about six requests, so the services page reads fewer services at once.
    private const int ParallelScorecards = 4;

    private TimeSpan CacheFor => TimeSpan.FromMinutes(options.Value.CacheMinutes);

    /// <summary>Lists the services in the configured account.</summary>
    /// <param name="cancellationToken">A token that stops the requests.</param>
    /// <returns>The services, and the repositories that are not services.</returns>
    public Task<CatalogSnapshot> GetCatalogAsync(CancellationToken cancellationToken) =>
        CachedAsync("catalog", ReadCatalogAsync, cancellationToken);

    /// <summary>Reads a repository and its scorecard.</summary>
    /// <param name="name">The repository name.</param>
    /// <param name="cancellationToken">A token that stops the requests.</param>
    /// <returns>The service, or null when the account has no repository by that name.</returns>
    public Task<ServiceDetails?> GetServiceAsync(string name, CancellationToken cancellationToken) =>
        CachedAsync($"service:{name.ToUpperInvariant()}", token => ReadServiceAsync(name, token), cancellationToken);

    /// <summary>
    /// Reads the scorecard of each service. It needs about six requests per service, so it is only done when GitHub is
    /// called with a token; without one it returns null.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="cancellationToken">A token that stops the requests.</param>
    /// <returns>Each service's checks by repository name, or null without a token.</returns>
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<CheckResult>>?> GetScorecardsAsync(
        IReadOnlyList<CatalogEntry> services, CancellationToken cancellationToken)
    {
        if (!access.HasToken)
        {
            return null;
        }

        Dictionary<string, IReadOnlyList<CheckResult>> scorecards = new(StringComparer.OrdinalIgnoreCase);
        await Parallel.ForEachAsync(
            services,
            new ParallelOptions { MaxDegreeOfParallelism = ParallelScorecards, CancellationToken = cancellationToken },
            async (entry, token) =>
            {
                ServiceDetails? details = await GetServiceAsync(entry.Repository.Name, token).ConfigureAwait(false);
                if (details is not null)
                {
                    lock (scorecards)
                    {
                        scorecards[entry.Repository.Name] = details.Checks;
                    }
                }
            }).ConfigureAwait(false);
        return scorecards;
    }

    /// <summary>Forgets what was read, so that the next request reads GitHub again.</summary>
    public void Refresh()
    {
        if (cache is MemoryCache memory)
        {
            memory.Clear();
        }
    }

    private async Task<CatalogSnapshot> ReadCatalogAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<GitHubRepository> repositories = await github.ListRepositoriesAsync(access.HasToken, cancellationToken).ConfigureAwait(false);
        List<GitHubRepository> active = [.. repositories.Where(repository => !repository.Archived)];
        CatalogEntry?[] entries = new CatalogEntry?[active.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, active.Count),
            new ParallelOptions { MaxDegreeOfParallelism = ParallelRequests, CancellationToken = cancellationToken },
            async (index, token) => entries[index] = await ReadEntryAsync(active[index], token).ConfigureAwait(false)).ConfigureAwait(false);

        return new CatalogSnapshot(
            options.Value.GitHub.Owner,
            [.. entries.OfType<CatalogEntry>()],
            [.. active.Where((_, index) => entries[index] is null)],
            time.GetUtcNow());
    }

    private async Task<CatalogEntry?> ReadEntryAsync(GitHubRepository repository, CancellationToken cancellationToken)
    {
        string? yaml = await github.GetFileAsync(repository.FullName, CatalogInfo.FileName, cancellationToken).ConfigureAwait(false);
        if (yaml is null)
        {
            return null;
        }

        CatalogParseResult parsed = CatalogInfoParser.Parse(yaml);
        return new CatalogEntry(repository, parsed.Info, parsed.Error);
    }

    private async Task<ServiceDetails?> ReadServiceAsync(string name, CancellationToken cancellationToken)
    {
        GitHubRepository? repository = await github.GetRepositoryAsync(name, cancellationToken).ConfigureAwait(false);
        if (repository is null)
        {
            return null;
        }

        string full = repository.FullName;
        Task<CatalogEntry?> entry = ReadEntryAsync(repository, cancellationToken);
        Task<GitHubWorkflowRun?> run = github.GetLatestCompletedRunAsync(full, repository.DefaultBranch, cancellationToken);
        Task<string?> pipeline = github.GetFileAsync(full, ".github/workflows/pipeline.yml", cancellationToken);
        Task<string?> agents = github.GetFileAsync(full, "AGENTS.md", cancellationToken);
        Task<string?> trivyIgnore = github.GetFileAsync(full, ".trivyignore", cancellationToken);
        Task<string?> latestTag = CachedAsync("factory-tag", ReadLatestFactoryTagAsync, cancellationToken);
        await Task.WhenAll(entry, run, pipeline, agents, trivyIgnore, latestTag).ConfigureAwait(false);

        ServiceFacts facts = new(
            repository,
            entry.Result?.Info,
            entry.Result?.Error,
            run.Result,
            pipeline.Result,
            latestTag.Result,
            agents.Result is not null,
            trivyIgnore.Result);
        Scorecard scorecard = new(styles, options.Value.FactoryRepository);
        DateTimeOffset now = time.GetUtcNow();
        return new ServiceDetails(facts, scorecard.Evaluate(facts, DateOnly.FromDateTime(now.UtcDateTime)), now);
    }

    private async Task<string?> ReadLatestFactoryTagAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<GitHubTag> tags = await github.ListTagsAsync(options.Value.FactoryRepository, cancellationToken).ConfigureAwait(false);
        return Scorecard.NewestReleaseTag(tags.Select(tag => tag.Name));
    }

    private async Task<T> CachedAsync<T>(string name, Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        string key = $"{access.CacheScope}:{name}";
        if (cache.TryGetValue(key, out T? cached))
        {
            return cached!;
        }

        T value = await read(cancellationToken).ConfigureAwait(false);
        if (CacheFor > TimeSpan.Zero)
        {
            cache.Set(key, value, CacheFor);
        }

        return value;
    }
}
