using System.Net;
using Factory.Portal.GitHub;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Factory.Portal.Tests;

[TestFixture]
internal sealed class GitHubClientTests
{
    private static GitHubClient Client(FakeGitHub fake)
    {
        PortalOptions options = new() { GitHub = new GitHubOptions { Owner = "acme" } };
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

        IReadOnlyList<GitHubRepository> repositories = await Client(fake).ListRepositoriesAsync(authenticated: false, CancellationToken.None);

        Assert.That(repositories.Select(repository => repository.Name), Is.EqualTo(new[] { "alpha", "zeta" }));
        Assert.That(repositories[0].HtmlUrl, Is.EqualTo(new Uri("https://github.com/acme/alpha")));
        Assert.That(repositories[0].DefaultBranch, Is.EqualTo("main"));
    }

    [Test]
    public async Task With_a_token_private_repositories_are_listed_and_only_the_owners_kept()
    {
        using FakeGitHub fake = new FakeGitHub()
            .Json("/user/repos?affiliation=owner,organization_member&per_page=100", $"[{FakeGitHub.Repository("mine")},{FakeGitHub.Repository("theirs", owner: "other")}]");

        IReadOnlyList<GitHubRepository> repositories = await Client(fake).ListRepositoriesAsync(authenticated: true, CancellationToken.None);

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
    public async Task Requests_carry_the_api_version_and_the_configured_token()
    {
        using FakeGitHub fake = new();
        PortalOptions options = new() { GitHub = new GitHubOptions { Owner = "acme", Token = "test-token" } };
        GitHubAccess access = new(new HttpContextAccessor(), Options.Create(options));
        using GitHubTokenHandler handler = new(access) { InnerHandler = fake };
        using HttpClient http = new(handler);
        GitHubClient.Configure(http, options.GitHub);

        await new GitHubClient(http, Options.Create(options)).GetRepositoryAsync("orders", CancellationToken.None);

        Assert.That(access.HasToken, Is.True);
        Assert.That(access.Login, Is.Null, "Without sign-in set up there is no user.");
        Assert.That(fake.Calls.Single().Authorization, Is.EqualTo("Bearer test-token"));
        Assert.That(http.DefaultRequestHeaders.GetValues("X-GitHub-Api-Version"), Is.EqualTo(new[] { "2022-11-28" }));
        Assert.That(http.DefaultRequestHeaders.UserAgent.ToString(), Does.StartWith("Factory.Portal"));
    }

    [Test]
    public async Task Without_a_token_requests_are_anonymous()
    {
        using FakeGitHub fake = new();
        PortalOptions options = new() { GitHub = new GitHubOptions { Owner = "acme" } };
        GitHubAccess access = new(new HttpContextAccessor(), Options.Create(options));
        using GitHubTokenHandler handler = new(access) { InnerHandler = fake };
        using HttpClient http = new(handler) { BaseAddress = options.GitHub.ApiUrl };

        await new GitHubClient(http, Options.Create(options)).GetRepositoryAsync("orders", CancellationToken.None);

        Assert.That(access.HasToken, Is.False);
        Assert.That(fake.Calls.Single().Authorization, Is.Null);
    }

    [TestCase(true, "/user/repos")]
    [TestCase(false, "/orgs/acme/repos")]
    public async Task A_repository_is_created_under_the_user_or_the_organization(bool ownerIsUser, string path)
    {
        using FakeGitHub fake = new FakeGitHub().Answer(HttpMethod.Post, path, FakeGitHub.Repository("orders"));

        GitHubRepository created = await Client(fake).CreateRepositoryAsync("acme", ownerIsUser, "orders", "Takes orders.", isPrivate: true, CancellationToken.None);

        Assert.That(created.FullName, Is.EqualTo("acme/orders"));
        string body = fake.Calls.Single().Body!;
        Assert.That(body, Does.Contain("\"name\":\"orders\"").And.Contain("\"private\":true").And.Contain("\"auto_init\":false"));
    }

    [Test]
    public async Task A_repository_that_exists_already_is_reported()
    {
        using FakeGitHub fake = new FakeGitHub().Answer(HttpMethod.Post, "/user/repos", """{"message":"Repository creation failed."}""", HttpStatusCode.UnprocessableEntity);

        GitHubApiException exception = (await Assert.ThrowsAsync<GitHubApiException>(
            () => Client(fake).CreateRepositoryAsync("acme", true, "orders", null, true, CancellationToken.None)))!;

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.UnprocessableEntity));
    }

    [Test]
    public async Task A_missing_repository_is_still_null_and_not_retried()
    {
        using FakeGitHub fake = new();

        Assert.That(await Client(fake).GetRepositoryAsync("missing", CancellationToken.None), Is.Null);
        Assert.That(fake.Calls, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task An_empty_repository_has_nothing_at_its_root()
    {
        using FakeGitHub fake = new FakeGitHub().Json("/repos/acme/full/contents/", """[{"name":"README.md","type":"file"},{"name":"src","type":"dir"}]""");

        Assert.That(await Client(fake).ListRootAsync("acme/empty", CancellationToken.None), Is.Empty);
        Assert.That(await Client(fake).ListRootAsync("acme/full", CancellationToken.None), Is.EqualTo(new[] { "README.md", "src" }));
    }
}
