using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Factory.Portal.GitHub;

/// <summary>A repository, as the GitHub API returns it.</summary>
/// <param name="Name">The repository name.</param>
/// <param name="FullName">The repository as <c>owner/name</c>.</param>
/// <param name="Description">The repository description, or null.</param>
/// <param name="HtmlUrl">The repository's page.</param>
/// <param name="DefaultBranch">The default branch.</param>
/// <param name="Archived">Whether the repository is archived.</param>
/// <param name="Fork">Whether the repository is a fork.</param>
/// <param name="Private">Whether the repository is private.</param>
/// <param name="Owner">The owner.</param>
public sealed record GitHubRepository(
    string Name,
    string FullName,
    string? Description,
    Uri HtmlUrl,
    string DefaultBranch,
    bool Archived,
    bool Fork,
    bool Private,
    GitHubAccount Owner);

/// <summary>A user or organization.</summary>
/// <param name="Login">The login.</param>
public sealed record GitHubAccount(string Login);

/// <summary>A GitHub Actions workflow run.</summary>
/// <param name="Name">The workflow name.</param>
/// <param name="Status">The status, for example <c>completed</c>.</param>
/// <param name="Conclusion">The conclusion of a completed run, for example <c>success</c>, or null.</param>
/// <param name="HtmlUrl">The run's page.</param>
/// <param name="HeadBranch">The branch it ran on.</param>
/// <param name="CreatedAt">When it started.</param>
public sealed record GitHubWorkflowRun(
    string? Name,
    string Status,
    string? Conclusion,
    Uri HtmlUrl,
    string? HeadBranch,
    DateTimeOffset CreatedAt);

/// <summary>A git tag.</summary>
/// <param name="Name">The tag name.</param>
public sealed record GitHubTag(string Name);

/// <summary>A GitHub API request that failed.</summary>
public sealed class GitHubApiException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="GitHubApiException"/> class.</summary>
    public GitHubApiException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitHubApiException"/> class.</summary>
    /// <param name="message">What failed.</param>
    public GitHubApiException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="GitHubApiException"/> class.</summary>
    /// <param name="message">What failed.</param>
    /// <param name="innerException">The cause.</param>
    public GitHubApiException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Gets the HTTP status code, or null.</summary>
    public HttpStatusCode? StatusCode { get; init; }

    /// <summary>Gets when the rate limit resets, when the request failed because of it.</summary>
    public DateTimeOffset? RateLimitResetsAt { get; init; }
}

/// <summary>Reads repositories, files, workflow runs and tags through the GitHub REST API.</summary>
/// <param name="http">The client, set up by <see cref="Configure"/>.</param>
/// <param name="options">The portal settings.</param>
public sealed class GitHubClient(HttpClient http, IOptions<PortalOptions> options)
{
    private const int PageSize = 100;

    // Stops a misconfigured owner with thousands of repositories from using up the rate limit.
    private const int MaxPages = 10;

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <summary>Sets the address and headers that every request needs.</summary>
    /// <param name="http">The client.</param>
    /// <param name="github">The GitHub settings.</param>
    public static void Configure(HttpClient http, GitHubOptions github)
    {
        http.BaseAddress = github.ApiUrl;
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Factory.Portal", "1.0"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        if (!string.IsNullOrWhiteSpace(github.Token))
        {
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", github.Token);
        }
    }

    /// <summary>
    /// Lists the owner's repositories. With a token, private repositories that the token can read are included.
    /// </summary>
    /// <param name="cancellationToken">A token that stops the requests.</param>
    /// <returns>The repositories, by name.</returns>
    public async Task<IReadOnlyList<GitHubRepository>> ListRepositoriesAsync(CancellationToken cancellationToken)
    {
        GitHubOptions github = options.Value.GitHub;
        bool authenticated = !string.IsNullOrWhiteSpace(github.Token);

        // /users/{owner}/repos lists only public repositories, even with a token. /user/repos lists every
        // repository the token can read, from which the owner's are kept.
        string first = authenticated
            ? $"user/repos?affiliation=owner,organization_member&per_page={PageSize}"
            : $"users/{Uri.EscapeDataString(github.Owner)}/repos?type=owner&per_page={PageSize}";

        List<GitHubRepository> repositories = [];
        Uri? next = new(first, UriKind.Relative);
        for (int page = 0; next is not null && page < MaxPages; page++)
        {
            using HttpResponseMessage response = await http.GetAsync(next, cancellationToken).ConfigureAwait(false);
            await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
            List<GitHubRepository> items = await response.Content.ReadFromJsonAsync<List<GitHubRepository>>(SerializerOptions, cancellationToken).ConfigureAwait(false)
                ?? [];
            repositories.AddRange(items);
            next = NextPage(response);
        }

        return [.. repositories
            .Where(repository => string.Equals(repository.Owner.Login, github.Owner, StringComparison.OrdinalIgnoreCase))
            .OrderBy(repository => repository.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Reads one of the owner's repositories.</summary>
    /// <param name="name">The repository name.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The repository, or null when there is none by that name.</returns>
    public async Task<GitHubRepository?> GetRepositoryAsync(string name, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.GetAsync(RepositoryPath(options.Value.GitHub.Owner, name), cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<GitHubRepository>(SerializerOptions, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a file from a repository's default branch.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="path">The file's path in the repository.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The file's text, or null when there is no such file.</returns>
    public async Task<string?> GetFileAsync(string repository, string path, CancellationToken cancellationToken)
    {
        string escaped = string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
        using HttpRequestMessage request = new(HttpMethod.Get, $"repos/{repository}/contents/{escaped}");
        request.Headers.Accept.Clear();
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github.raw+json"));
        using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the latest completed workflow run on a branch.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The run, or null when no run has completed on the branch.</returns>
    public async Task<GitHubWorkflowRun?> GetLatestCompletedRunAsync(string repository, string branch, CancellationToken cancellationToken)
    {
        string path = $"repos/{repository}/actions/runs?branch={Uri.EscapeDataString(branch)}&status=completed&exclude_pull_requests=true&per_page=1";
        using HttpResponseMessage response = await http.GetAsync(new Uri(path, UriKind.Relative), cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        WorkflowRunsPage? page = await response.Content.ReadFromJsonAsync<WorkflowRunsPage>(SerializerOptions, cancellationToken).ConfigureAwait(false);
        return page?.WorkflowRuns is [GitHubWorkflowRun latest, ..] ? latest : null;
    }

    /// <summary>Lists a repository's tags, newest first as GitHub orders them.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>Up to 100 tags; none when the repository does not exist.</returns>
    public async Task<IReadOnlyList<GitHubTag>> ListTagsAsync(string repository, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.GetAsync(new Uri($"repos/{repository}/tags?per_page={PageSize}", UriKind.Relative), cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return [];
        }

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<List<GitHubTag>>(SerializerOptions, cancellationToken).ConfigureAwait(false) ?? [];
    }

    private static Uri RepositoryPath(string owner, string name) =>
        new($"repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}", UriKind.Relative);

    // GitHub pages with a Link header: <https://api.github.com/...&page=2>; rel="next", <...>; rel="last".
    private static Uri? NextPage(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Link", out IEnumerable<string>? values))
        {
            return null;
        }

        foreach (string link in values.SelectMany(value => value.Split(',')))
        {
            string[] parts = link.Split(';', StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && parts[1] == "rel=\"next\"" && parts[0].StartsWith('<') && parts[0].EndsWith('>'))
            {
                return new Uri(parts[0][1..^1], UriKind.Absolute);
            }
        }

        return null;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        string? remaining = Header(response, "x-ratelimit-remaining");
        string? reset = Header(response, "x-ratelimit-reset");
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests && remaining == "0"
            && long.TryParse(reset, NumberStyles.Integer, CultureInfo.InvariantCulture, out long seconds))
        {
            DateTimeOffset resetsAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
            throw new GitHubApiException(
                $"GitHub's API rate limit is used up until {resetsAt:HH:mm} UTC. Set Portal__GitHub__Token to a token to raise it from 60 to 5,000 requests an hour.")
            {
                StatusCode = response.StatusCode,
                RateLimitResetsAt = resetsAt,
            };
        }

        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        string detail = body.Length > 200 ? body[..200] : body;
        throw new GitHubApiException($"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase} for {response.RequestMessage?.RequestUri?.PathAndQuery}: {detail}")
        {
            StatusCode = response.StatusCode,
        };
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out IEnumerable<string>? values) ? values.FirstOrDefault() : null;

    private sealed record WorkflowRunsPage([property: JsonPropertyName("workflow_runs")] IReadOnlyList<GitHubWorkflowRun> WorkflowRuns);
}
