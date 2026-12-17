using System.Net;
using Factory.Portal.GitHub;
using Microsoft.Extensions.Options;

namespace Factory.Portal.Tests;

[TestFixture]
internal sealed class GitHubClientTests
{
    private static GitHubClient Client(FakeGitHub fake, string? token = null)
    {
        PortalOptions options = new() { GitHub = new GitHubOptions { Owner = "acme", Token = token } };
        HttpClient http = new(fake);
        GitHubClient.Configure(http, options.GitHub);
        return new GitHubClient(http, Options.Create(options));
    }

    [Test]
    public async Task Repositories_are_read_page_by_page()
    {
        using FakeGitHub fake = new FakeGitHub()
            .Json("/users/acme/repos?type=owner&per_page=100", $"[{FakeGitHub.Repository("zeta")}]", "<https://api.github.com/users/acme/repos?type=owner&per_page=100&page=2>; rel=\"next\"")
            .Json("/users/acme/repos?type=owner&per_page=100&page=2", $"[{FakeGitHub.Repository("alpha")}]");

        IReadOnlyList<GitHubRepository> repositories = await Client(fake).ListRepositoriesAsync(CancellationToken.None);

        Assert.That(repositories.Select(repository => repository.Name), Is.EqualTo(new[] { "alpha", "zeta" }));
        Assert.That(repositories[0].HtmlUrl, Is.EqualTo(new Uri("https://github.com/acme/alpha")));
        Assert.That(repositories[0].DefaultBranch, Is.EqualTo("main"));
    }

    [Test]
    public async Task With_a_token_private_repositories_are_listed_and_only_the_owners_kept()
    {
        using FakeGitHub fake = new FakeGitHub()
            .Json("/user/repos?affiliation=owner,organization_member&per_page=100", $"[{FakeGitHub.Repository("mine")},{FakeGitHub.Repository("theirs", owner: "other")}]");

        IReadOnlyList<GitHubRepository> repositories = await Client(fake, token: "test-token").ListRepositoriesAsync(CancellationToken.None);

        Assert.That(repositories.Select(repository => repository.Name), Is.EqualTo(new[] { "mine" }));
    }

    [Test]
    public async Task A_file_is_read_raw_and_a_missing_one_is_null()
    {
        using FakeGitHub fake = new FakeGitHub().File("acme/orders", "catalog-info.yaml", "kind: Component");
        GitHubClient client = Client(fake);

        Assert.That(await client.GetFileAsync("acme/orders", "catalog-info.yaml", CancellationToken.None), Is.EqualTo("kind: Component"));
        Assert.That(await client.GetFileAsync("acme/orders", "AGENTS.md", CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task The_latest_completed_run_is_the_first_one_github_returns()
    {
        using FakeGitHub fake = new FakeGitHub().Json(
            "/repos/acme/orders/actions/runs?branch=main&status=completed&exclude_pull_requests=true&per_page=1",
            """{"total_count":2,"workflow_runs":[{"name":"Pipeline","status":"completed","conclusion":"failure","html_url":"https://github.com/acme/orders/actions/runs/9","head_branch":"main","created_at":"2026-12-16T10:00:00Z"}]}""");

        GitHubWorkflowRun? run = await Client(fake).GetLatestCompletedRunAsync("acme/orders", "main", CancellationToken.None);

        Assert.That(run, Is.Not.Null);
        Assert.That((run!.Name, run.Conclusion, run.CreatedAt.Day), Is.EqualTo(("Pipeline", "failure", 16)));
    }

    [Test]
    public async Task A_used_up_rate_limit_says_when_it_resets_and_what_to_do()
    {
        using FakeGitHub fake = new FakeGitHub().Route("/repos/acme/orders", () =>
        {
            HttpResponseMessage response = new(HttpStatusCode.Forbidden) { Content = new StringContent("""{"message":"API rate limit exceeded"}""") };
            response.Headers.Add("x-ratelimit-remaining", "0");
            response.Headers.Add("x-ratelimit-reset", "1797508800");
            return response;
        });

        GitHubApiException exception = (await Assert.ThrowsAsync<GitHubApiException>(() => Client(fake).GetRepositoryAsync("orders", CancellationToken.None)))!;

        Assert.That(exception.RateLimitResetsAt, Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(1797508800)));
        Assert.That(exception.Message, Does.Contain("Portal__GitHub__Token"));
    }

    [Test]
    public async Task Requests_carry_the_api_version_and_the_token()
    {
        HttpRequestMessage? seen = null;
        using FakeGitHub fake = new FakeGitHub().Route("/repos/acme/orders", () =>
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using HttpClient http = new(fake);
        GitHubClient.Configure(http, new GitHubOptions { Owner = "acme", Token = "test-token" });
        using HttpRequestMessage request = new(HttpMethod.Get, "repos/acme/orders");
        using HttpResponseMessage response = await http.SendAsync(request);
        seen = response.RequestMessage;

        Assert.That(seen!.Headers.Authorization?.ToString(), Is.EqualTo("Bearer test-token"));
        Assert.That(seen.Headers.GetValues("X-GitHub-Api-Version"), Is.EqualTo(new[] { "2022-11-28" }));
        Assert.That(seen.Headers.UserAgent.ToString(), Does.StartWith("Factory.Portal"));
    }
}
