using System.Globalization;
using System.Text.RegularExpressions;
using Factory.Core;
using Factory.Portal.GitHub;

namespace Factory.Portal.Scorecards;

/// <summary>How a service does on one check.</summary>
public enum CheckStatus
{
    /// <summary>The service meets the check.</summary>
    Pass,

    /// <summary>The service should change, but nothing is broken.</summary>
    Warn,

    /// <summary>Something needs fixing.</summary>
    Fail,
}

/// <summary>The result of one check.</summary>
/// <param name="Name">The check.</param>
/// <param name="Status">How the service did.</param>
/// <param name="Reason">Why, in one line.</param>
public sealed record CheckResult(string Name, CheckStatus Status, string Reason);

/// <summary>What the scorecard looks at, read from the service's repository.</summary>
/// <param name="Repository">The repository.</param>
/// <param name="Catalog">The parsed <c>catalog-info.yaml</c>, or null.</param>
/// <param name="CatalogError">Why <c>catalog-info.yaml</c> could not be read, or null when it is missing or fine.</param>
/// <param name="LatestRun">The latest completed workflow run on the default branch, or null.</param>
/// <param name="Pipeline">The text of <c>.github/workflows/pipeline.yml</c>, or null.</param>
/// <param name="LatestFactoryTag">The factory's newest release tag, or null when it could not be read.</param>
/// <param name="HasAgentsFile">Whether the repository has an <c>AGENTS.md</c>.</param>
/// <param name="TrivyIgnore">The text of <c>.trivyignore</c>, or null.</param>
public sealed record ServiceFacts(
    GitHubRepository Repository,
    CatalogInfo? Catalog,
    string? CatalogError,
    GitHubWorkflowRun? LatestRun,
    string? Pipeline,
    string? LatestFactoryTag,
    bool HasAgentsFile,
    string? TrivyIgnore);

/// <summary>
/// Checks a service against the factory's current state: its template version against the pin, its CI, the factory
/// workflow release it calls, its agent instructions and its scan exceptions.
/// </summary>
/// <param name="styles">The factory's style catalog, with the pinned template versions.</param>
/// <param name="factoryRepository">The factory's repository, as <c>owner/name</c>.</param>
public sealed partial class Scorecard(StyleCatalog styles, string factoryRepository)
{
    /// <summary>The checks, in the order they are shown.</summary>
    public static readonly IReadOnlyList<string> CheckNames =
        ["Catalog entry", "Template version", "Continuous integration", "Factory workflows", "Agent instructions", "Scan exceptions"];

    /// <summary>Runs every check.</summary>
    /// <param name="facts">What was read from the repository.</param>
    /// <param name="today">Today's date, for the scan exceptions' expiry dates.</param>
    /// <returns>One result per check, in <see cref="CheckNames"/> order.</returns>
    public IReadOnlyList<CheckResult> Evaluate(ServiceFacts facts, DateOnly today) =>
    [
        CatalogEntry(facts),
        TemplateVersion(facts.Catalog),
        ContinuousIntegration(facts),
        FactoryWorkflows(facts.Pipeline, facts.LatestFactoryTag),
        AgentInstructions(facts.HasAgentsFile),
        ScanExceptions(facts.TrivyIgnore, today),
    ];

    /// <summary>Finds the newest release tag, such as <c>v1.2.1</c>, among <paramref name="tags"/>.</summary>
    /// <param name="tags">The tag names.</param>
    /// <returns>The newest <c>vMAJOR.MINOR.PATCH</c> tag, or null when there is none.</returns>
    public static string? NewestReleaseTag(IEnumerable<string> tags) =>
        tags.Select(tag => (Tag: tag, Version: ReleaseVersion(tag)))
            .Where(tag => tag.Version is not null)
            .OrderByDescending(tag => tag.Version)
            .Select(tag => tag.Tag)
            .FirstOrDefault();

    private static CheckResult CatalogEntry(ServiceFacts facts)
    {
        const string name = "Catalog entry";
        if (facts.Catalog is not null)
        {
            string owner = facts.Catalog.Owner;
            return owner == CatalogInfo.UnknownOwner
                ? new CheckResult(name, CheckStatus.Warn, "catalog-info.yaml has no owner yet: set spec.owner.")
                : new CheckResult(name, CheckStatus.Pass, $"catalog-info.yaml names {facts.Catalog.Name}, owned by {owner}.");
        }

        return facts.CatalogError is not null
            ? new CheckResult(name, CheckStatus.Fail, $"catalog-info.yaml cannot be read: {facts.CatalogError}")
            : new CheckResult(name, CheckStatus.Fail, "There is no catalog-info.yaml at the root of the repository.");
    }

    private CheckResult TemplateVersion(CatalogInfo? catalog)
    {
        const string name = "Template version";
        if (catalog is null)
        {
            return new CheckResult(name, CheckStatus.Warn, "Unknown: there is no catalog entry to say which template it came from.");
        }

        if (catalog.Style is not { } key)
        {
            return new CheckResult(name, CheckStatus.Warn, $"Unknown: catalog-info.yaml has no {CatalogInfo.StyleAnnotation} annotation.");
        }

        if (styles.Find(key) is not { } style)
        {
            return new CheckResult(name, CheckStatus.Fail, $"The style '{key}' is not in the factory's catalog.");
        }

        if (catalog.TemplateVersion is not { } created)
        {
            return new CheckResult(name, CheckStatus.Warn, $"Unknown: catalog-info.yaml has no {CatalogInfo.TemplateVersionAnnotation} annotation.");
        }

        if (!Version.TryParse(created, out Version? createdVersion) || !Version.TryParse(style.Version, out Version? pinnedVersion))
        {
            return created == style.Version
                ? new CheckResult(name, CheckStatus.Pass, $"Created from {style.Key} {created}, the version the factory pins.")
                : new CheckResult(name, CheckStatus.Warn, $"Created from {style.Key} {created}; the factory pins {style.Version}.");
        }

        return createdVersion.CompareTo(pinnedVersion) switch
        {
            < 0 => new CheckResult(name, CheckStatus.Warn, $"Created from {style.Key} {created}; the factory now pins {style.Version}."),
            0 => new CheckResult(name, CheckStatus.Pass, $"Created from {style.Key} {created}, the version the factory pins."),
            _ => new CheckResult(name, CheckStatus.Pass, $"Created from {style.Key} {created}, newer than the factory's pin ({style.Version})."),
        };
    }

    private static CheckResult ContinuousIntegration(ServiceFacts facts)
    {
        const string name = "Continuous integration";
        string branch = facts.Repository.DefaultBranch;
        if (facts.LatestRun is not { } run)
        {
            return new CheckResult(name, CheckStatus.Warn, $"No workflow run has completed on {branch}.");
        }

        string what = $"{run.Name ?? "The latest run"} on {branch} ({run.CreatedAt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})";
        return run.Conclusion switch
        {
            "success" => new CheckResult(name, CheckStatus.Pass, $"{what} succeeded."),
            "failure" or "timed_out" or "startup_failure" => new CheckResult(name, CheckStatus.Fail, $"{what} ended with {run.Conclusion}."),
            _ => new CheckResult(name, CheckStatus.Warn, $"{what} ended with {run.Conclusion ?? "no conclusion"}."),
        };
    }

    private CheckResult FactoryWorkflows(string? pipeline, string? latestTag)
    {
        const string name = "Factory workflows";
        if (pipeline is null)
        {
            return new CheckResult(name, CheckStatus.Warn, "There is no .github/workflows/pipeline.yml; create the service with --ci github to get one.");
        }

        Regex uses = new(
            $@"^\s*uses:\s*['""]?{Regex.Escape(factoryRepository)}/\.github/workflows/[\w.-]+@(?<ref>[^\s'""#]+)",
            RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
        List<string> refs = [.. uses.Matches(pipeline).Select(match => match.Groups["ref"].Value).Distinct(StringComparer.Ordinal)];
        if (refs.Count == 0)
        {
            return new CheckResult(name, CheckStatus.Warn, $"pipeline.yml does not call {factoryRepository}'s workflows.");
        }

        if (refs.Count > 1)
        {
            return new CheckResult(name, CheckStatus.Fail, $"pipeline.yml calls different factory releases: {string.Join(", ", refs)}. Use one.");
        }

        string pinned = refs[0];
        if (ReleaseVersion(pinned) is not { } pinnedVersion)
        {
            return new CheckResult(name, CheckStatus.Warn, $"pipeline.yml calls the factory's workflows at {pinned}, not at a release tag.");
        }

        if (latestTag is null || ReleaseVersion(latestTag) is not { } latestVersion)
        {
            return new CheckResult(name, CheckStatus.Pass, $"pipeline.yml calls factory release {pinned}; the newest release could not be read.");
        }

        return pinnedVersion < latestVersion
            ? new CheckResult(name, CheckStatus.Warn, $"pipeline.yml calls factory release {pinned}; the newest is {latestTag}.")
            : new CheckResult(name, CheckStatus.Pass, $"pipeline.yml calls the newest factory release, {pinned}.");
    }

    private static CheckResult AgentInstructions(bool hasAgentsFile) =>
        hasAgentsFile
            ? new CheckResult("Agent instructions", CheckStatus.Pass, "AGENTS.md is there for coding agents.")
            : new CheckResult("Agent instructions", CheckStatus.Warn, "There is no AGENTS.md; create the service with --agents generic or claude to get one.");

    private static CheckResult ScanExceptions(string? trivyIgnore, DateOnly today)
    {
        const string name = "Scan exceptions";
        if (trivyIgnore is null)
        {
            return new CheckResult(name, CheckStatus.Pass, "There is no .trivyignore, so the image scan has no exceptions.");
        }

        List<(string Id, DateOnly? Expires)> entries = [];
        foreach (string line in trivyIgnore.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            string[] tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            DateOnly? expires = tokens.Skip(1)
                .Where(token => token.StartsWith("exp:", StringComparison.Ordinal))
                .Select(token => DateOnly.TryParseExact(token[4..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date) ? date : (DateOnly?)null)
                .FirstOrDefault();
            entries.Add((tokens[0], expires));
        }

        if (entries.Count == 0)
        {
            return new CheckResult(name, CheckStatus.Pass, ".trivyignore has no exceptions.");
        }

        List<string> expired = [.. entries.Where(entry => entry.Expires < today).Select(entry => $"{entry.Id} ({entry.Expires:yyyy-MM-dd})")];
        if (expired.Count > 0)
        {
            return new CheckResult(name, CheckStatus.Fail, $"Expired exceptions: {string.Join(", ", expired)}. Fix them or renew the dates.");
        }

        List<string> undated = [.. entries.Where(entry => entry.Expires is null).Select(entry => entry.Id)];
        if (undated.Count > 0)
        {
            return new CheckResult(name, CheckStatus.Warn, $"Exceptions without an exp: date: {string.Join(", ", undated)}.");
        }

        DateOnly next = entries.Min(entry => entry.Expires!.Value);
        string count = entries.Count == 1 ? "1 exception" : $"{entries.Count} exceptions";
        return new CheckResult(name, CheckStatus.Pass, $"{count}, all dated; the first expires {next.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.");
    }

    private static Version? ReleaseVersion(string tag)
    {
        Match match = ReleaseTag().Match(tag);
        return match.Success ? new Version(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture)) : null;
    }

    [GeneratedRegex(@"\Av(\d{1,9})\.(\d{1,9})\.(\d{1,9})\z", RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseTag();
}
