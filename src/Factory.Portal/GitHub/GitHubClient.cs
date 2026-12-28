using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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

/// <summary>A file in a tree to create: its text inline, or the SHA of a blob.</summary>
/// <param name="Path">The path in the repository.</param>
/// <param name="Mode">The file mode: <c>100644</c>, or <c>100755</c> for an executable.</param>
/// <param name="Type">Always <c>blob</c>.</param>
/// <param name="Sha">The blob's SHA, or null when <paramref name="Content"/> is given.</param>
/// <param name="Content">The file's UTF-8 text, or null when <paramref name="Sha"/> is given.</param>
public sealed record GitTreeEntry(
    string Path,
    string Mode,
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Sha,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Content);

/// <summary>A file on a branch, with what replacing it needs.</summary>
/// <param name="Text">The file's text.</param>
/// <param name="Sha">The file's blob SHA.</param>
public sealed record GitHubFile(string Text, string Sha);

/// <summary>A pull request.</summary>
/// <param name="Number">The number.</param>
/// <param name="HtmlUrl">The pull request's page.</param>
public sealed record GitHubPullRequest(int Number, Uri HtmlUrl);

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

    /// <summary>
    /// Sets the address and headers that every request needs. The token is added per request by
    /// <see cref="GitHubTokenHandler"/>, because it depends on who is signed in.
    /// </summary>
    /// <param name="http">The client.</param>
    /// <param name="github">The GitHub settings.</param>
    public static void Configure(HttpClient http, GitHubOptions github)
    {
        http.BaseAddress = github.ApiUrl;
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Factory.Portal", "1.0"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    /// <summary>
    /// Lists the owner's repositories. With a token, private repositories that the token can read are included.
    /// </summary>
    /// <param name="authenticated">Whether requests carry a token (see <see cref="GitHubAccess.HasToken"/>).</param>
    /// <param name="cancellationToken">A token that stops the requests.</param>
    /// <returns>The repositories, by name.</returns>
    public async Task<IReadOnlyList<GitHubRepository>> ListRepositoriesAsync(bool authenticated, CancellationToken cancellationToken)
    {
        GitHubOptions github = options.Value.GitHub;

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

    /// <summary>Lists the names of the files and folders at the root of a repository's default branch.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The names, or an empty list when the repository has no commits yet.</returns>
    public async Task<IReadOnlyList<string>> ListRootAsync(string repository, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.GetAsync(new Uri($"repos/{repository}/contents/", UriKind.Relative), cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            // GitHub answers "This repository is empty." with a 404.
            return [];
        }

        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        List<ContentItem>? items = await response.Content.ReadFromJsonAsync<List<ContentItem>>(SerializerOptions, cancellationToken).ConfigureAwait(false);
        return [.. (items ?? []).Select(item => item.Name)];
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

    /// <summary>
    /// Creates an empty repository: under the signed-in user when <paramref name="owner"/> is that user, otherwise in
    /// the organization <paramref name="owner"/>.
    /// </summary>
    /// <param name="owner">The user or organization.</param>
    /// <param name="ownerIsUser">Whether <paramref name="owner"/> is the signed-in user.</param>
    /// <param name="name">The repository name.</param>
    /// <param name="description">The description, or null.</param>
    /// <param name="isPrivate">Whether the repository is private.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The repository.</returns>
    public async Task<GitHubRepository> CreateRepositoryAsync(
        string owner, bool ownerIsUser, string name, string? description, bool isPrivate, CancellationToken cancellationToken)
    {
        Uri path = ownerIsUser ? new Uri("user/repos", UriKind.Relative) : new Uri($"orgs/{Uri.EscapeDataString(owner)}/repos", UriKind.Relative);
        using HttpResponseMessage response = await http.PostAsJsonAsync(
            path,
            new { name, description, @private = isPrivate, auto_init = false, has_wiki = false },
            SerializerOptions,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<GitHubRepository>(SerializerOptions, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// Writes one file with the contents API, which, unlike the Git Data API, also works on an empty repository:
    /// it makes the repository's first commit on its default branch.
    /// </summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="content">The file's bytes.</param>
    /// <param name="message">The commit message.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The commit's SHA.</returns>
    public async Task<string> PutFileAsync(string repository, string path, byte[] content, string message, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.PutAsJsonAsync(
            new Uri($"repos/{repository}/contents/{string.Join('/', path.Split('/').Select(Uri.EscapeDataString))}", UriKind.Relative),
            new { message, content = Convert.ToBase64String(content) },
            SerializerOptions,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        PutFileResult? result = await response.Content.ReadFromJsonAsync<PutFileResult>(SerializerOptions, cancellationToken).ConfigureAwait(false);
        return result!.Commit.Sha;
    }

    /// <summary>Stores a file's bytes as a blob.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="content">The bytes.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The blob's SHA.</returns>
    public Task<string> CreateBlobAsync(string repository, byte[] content, CancellationToken cancellationToken) =>
        PostForShaAsync($"repos/{repository}/git/blobs", new { content = Convert.ToBase64String(content), encoding = "base64" }, cancellationToken);

    /// <summary>Creates a tree from scratch, with no base tree.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="entries">The files.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The tree's SHA.</returns>
    public Task<string> CreateTreeAsync(string repository, IReadOnlyList<GitTreeEntry> entries, CancellationToken cancellationToken) =>
        PostForShaAsync($"repos/{repository}/git/trees", new { tree = entries }, cancellationToken);

    /// <summary>Creates a commit.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="message">The message.</param>
    /// <param name="tree">The tree's SHA.</param>
    /// <param name="parents">The parent commits' SHAs; none for a first commit.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The commit's SHA.</returns>
    public Task<string> CreateCommitAsync(string repository, string message, string tree, IReadOnlyList<string> parents, CancellationToken cancellationToken) =>
        PostForShaAsync($"repos/{repository}/git/commits", new { message, tree, parents }, cancellationToken);

    /// <summary>Points a branch at a commit.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="sha">The commit's SHA.</param>
    /// <param name="force">Whether the branch may move to a commit that does not descend from its current one.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>A task that completes when the branch has moved.</returns>
    public async Task UpdateBranchAsync(string repository, string branch, string sha, bool force, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.PatchAsJsonAsync(
            new Uri($"repos/{repository}/git/refs/heads/{Uri.EscapeDataString(branch)}", UriKind.Relative),
            new { sha, force },
            SerializerOptions,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads any repository the caller can see.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The repository.</returns>
    public Task<GitHubRepository> GetRepositoryBySlugAsync(string repository, CancellationToken cancellationToken) =>
        GetAsync<GitHubRepository>($"repos/{repository}", cancellationToken);

    /// <summary>Reads the commit a branch points at.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The commit's SHA.</returns>
    public async Task<string> GetBranchHeadAsync(string repository, string branch, CancellationToken cancellationToken) =>
        (await GetAsync<GitReference>($"repos/{repository}/git/ref/heads/{EscapePath(branch)}", cancellationToken).ConfigureAwait(false)).Object.Sha;

    /// <summary>Reads a file as it is in one commit, to replace it later.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="commit">The commit's SHA.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The file.</returns>
    public async Task<GitHubFile> GetFileAtAsync(string repository, string path, string commit, CancellationToken cancellationToken)
    {
        FileContent file = await GetAsync<FileContent>($"repos/{repository}/contents/{EscapePath(path)}?ref={Uri.EscapeDataString(commit)}", cancellationToken)
            .ConfigureAwait(false);
        return new GitHubFile(Encoding.UTF8.GetString(Convert.FromBase64String(file.Content)), file.Sha);
    }

    /// <summary>Creates a branch.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="commit">The commit it starts at.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>A task that completes when the branch exists.</returns>
    public async Task CreateBranchAsync(string repository, string branch, string commit, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.PostAsJsonAsync(
            new Uri($"repos/{repository}/git/refs", UriKind.Relative), new { @ref = $"refs/heads/{branch}", sha = commit }, SerializerOptions, cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Replaces a file on a branch, with a commit of its own.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="path">The file's path.</param>
    /// <param name="text">The new text.</param>
    /// <param name="replaces">The blob SHA of the text it replaces; GitHub refuses when the file has changed since.</param>
    /// <param name="message">The commit message.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>A task that completes when the commit is made.</returns>
    public async Task ReplaceFileAsync(
        string repository, string branch, string path, string text, string replaces, string message, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.PutAsJsonAsync(
            new Uri($"repos/{repository}/contents/{EscapePath(path)}", UriKind.Relative),
            new { message, content = Convert.ToBase64String(Encoding.UTF8.GetBytes(text)), sha = replaces, branch },
            SerializerOptions,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Finds the open pull request from a branch of the repository itself.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="branch">The branch.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The pull request, or null.</returns>
    public async Task<GitHubPullRequest?> FindPullRequestAsync(string repository, string branch, CancellationToken cancellationToken)
    {
        string head = Uri.EscapeDataString($"{repository.Split('/')[0]}:{branch}");
        return (await GetAsync<List<GitHubPullRequest>>($"repos/{repository}/pulls?state=open&head={head}", cancellationToken).ConfigureAwait(false)).FirstOrDefault();
    }

    /// <summary>Opens a pull request.</summary>
    /// <param name="repository">The repository, as <c>owner/name</c>.</param>
    /// <param name="head">The branch with the change.</param>
    /// <param name="baseBranch">The branch to merge it into.</param>
    /// <param name="title">The title.</param>
    /// <param name="body">The description, in Markdown.</param>
    /// <param name="cancellationToken">A token that stops the request.</param>
    /// <returns>The pull request.</returns>
    public async Task<GitHubPullRequest> CreatePullRequestAsync(
        string repository, string head, string baseBranch, string title, string body, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.PostAsJsonAsync(
            new Uri($"repos/{repository}/pulls", UriKind.Relative), new { title, head, @base = baseBranch, body }, SerializerOptions, cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<GitHubPullRequest>(SerializerOptions, cancellationToken).ConfigureAwait(false))!;
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.GetAsync(new Uri(path, UriKind.Relative), cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<T>(SerializerOptions, cancellationToken).ConfigureAwait(false))!;
    }

    private static string EscapePath(string path) => string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    private async Task<string> PostForShaAsync(string path, object body, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await http.PostAsJsonAsync(new Uri(path, UriKind.Relative), body, SerializerOptions, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        GitObject? created = await response.Content.ReadFromJsonAsync<GitObject>(SerializerOptions, cancellationToken).ConfigureAwait(false);
        return created!.Sha;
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

    private sealed record GitObject(string Sha);

    private sealed record GitReference(GitObject Object);

    private sealed record FileContent(string Content, string Sha);

    private sealed record ContentItem(string Name);

    private sealed record PutFileResult(GitObject Commit);

    private sealed record WorkflowRunsPage([property: JsonPropertyName("workflow_runs")] IReadOnlyList<GitHubWorkflowRun> WorkflowRuns);
}
