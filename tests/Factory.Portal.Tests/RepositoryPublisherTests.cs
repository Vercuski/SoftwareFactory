using System.Net;
using System.Text;
using System.Text.Json;
using Factory.Core;
using Factory.Portal.Creation;
using Factory.Portal.GitHub;
using Factory.Tests;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Portal.Tests;

[TestFixture]
internal sealed class RepositoryPublisherTests
{
    private const string Repo = "/repos/acme/orders";

    private static readonly GitHubRepository Orders = new(
        "orders", "acme/orders", null, new Uri("https://github.com/acme/orders"), "main", false, false, true, new GitHubAccount("acme"));

    private string folder = null!;

    [SetUp]
    public void SetUp() => folder = Directory.CreateTempSubdirectory("portal-push-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(folder, recursive: true);

    private static (RepositoryPublisher Publisher, ServiceGenerator Generator, HttpClient Http) Create(FakeGitHub fake, InstantTime? time = null)
    {
        PortalOptions options = new() { GitHub = new GitHubOptions { Owner = "acme" } };
        HttpClient http = new(fake);
        GitHubClient.Configure(http, options.GitHub);
        StyleCatalog styles = SampleStyles.Catalog;
        ServiceGenerator generator = new(styles, NullLogger<ServiceGenerator>.Instance);
        return (new RepositoryPublisher(generator, new GitHubClient(http, Options.Create(options)), styles, Options.Create(options), time ?? new InstantTime(), NullLogger<RepositoryPublisher>.Instance), generator, http);
    }

    private static FakeGitHub PushRoutes() => new FakeGitHub()
        .Answer(HttpMethod.Put, $"{Repo}/contents/catalog-info.yaml", """{"commit":{"sha":"bootstrap"}}""")
        .Answer(HttpMethod.Post, $"{Repo}/git/blobs", """{"sha":"blob1"}""")
        .Answer(HttpMethod.Post, $"{Repo}/git/trees", """{"sha":"tree1"}""")
        .Answer(HttpMethod.Post, $"{Repo}/git/commits", """{"sha":"commit1"}""")
        .Answer(HttpMethod.Patch, $"{Repo}/git/refs/heads/main", """{"object":{"sha":"commit1"}}""", HttpStatusCode.OK);

    [Test]
    public async Task An_empty_repository_gets_every_file_in_one_commit_with_no_parent()
    {
        Directory.CreateDirectory(Path.Combine(folder, "src"));
        await File.WriteAllTextAsync(Path.Combine(folder, "catalog-info.yaml"), "kind: Component\n");
        await File.WriteAllTextAsync(Path.Combine(folder, "src", "Program.cs"), "Console.WriteLine(\"hi\");\r\n", new UTF8Encoding(true));
        await File.WriteAllTextAsync(Path.Combine(folder, "deploy.sh"), "#!/bin/sh\necho hi\n");
        await File.WriteAllBytesAsync(Path.Combine(folder, "icon.png"), [0x89, 0x50, 0x4E, 0x47, 0x00, 0xFF]);
        using FakeGitHub fake = PushRoutes();
        (RepositoryPublisher publisher, ServiceGenerator generator, HttpClient http) = Create(fake);
        using (generator)
        using (http)
        {
            (int files, string commit) = await publisher.PushAsync(Orders, folder, "Create Orders", CancellationToken.None);

            Assert.That((files, commit), Is.EqualTo((4, "commit1")));
        }

        // The contents API goes first: the Git Data API refuses a repository with no commits.
        Assert.That(fake.Calls[0].Method, Is.EqualTo(HttpMethod.Put));
        Assert.That(fake.Calls.Count(call => call.Path.EndsWith("/git/blobs", StringComparison.Ordinal)), Is.EqualTo(1), "Only the binary file is a blob.");

        using JsonDocument tree = JsonDocument.Parse(fake.Calls.Single(call => call.Path.EndsWith("/git/trees", StringComparison.Ordinal)).Body!);
        Dictionary<string, JsonElement> entries = tree.RootElement.GetProperty("tree").EnumerateArray().ToDictionary(entry => entry.GetProperty("path").GetString()!);
        Assert.That(tree.RootElement.TryGetProperty("base_tree", out _), Is.False);
        Assert.That(entries.Keys, Is.EquivalentTo(new[] { "catalog-info.yaml", "deploy.sh", "icon.png", "src/Program.cs" }));
        Assert.That(entries["icon.png"].GetProperty("sha").GetString(), Is.EqualTo("blob1"));
        Assert.That(entries["icon.png"].TryGetProperty("content", out _), Is.False);
        Assert.That(entries["src/Program.cs"].GetProperty("content").GetString(), Is.EqualTo("\uFEFFConsole.WriteLine(\"hi\");\r\n"), "The BOM and CRLF are kept.");
        Assert.That(entries["deploy.sh"].GetProperty("mode").GetString(), Is.EqualTo("100755"));
        Assert.That(entries["catalog-info.yaml"].GetProperty("mode").GetString(), Is.EqualTo("100644"));

        using JsonDocument commitBody = JsonDocument.Parse(fake.Calls.Single(call => call.Path.EndsWith("/git/commits", StringComparison.Ordinal)).Body!);
        Assert.That(commitBody.RootElement.GetProperty("parents").GetArrayLength(), Is.Zero);
        Assert.That(commitBody.RootElement.GetProperty("tree").GetString(), Is.EqualTo("tree1"));

        using JsonDocument reference = JsonDocument.Parse(fake.Calls[^1].Body!);
        Assert.That(fake.Calls[^1].Method, Is.EqualTo(HttpMethod.Patch));
        Assert.That(reference.RootElement.GetProperty("sha").GetString(), Is.EqualTo("commit1"));
        Assert.That(reference.RootElement.GetProperty("force").GetBoolean(), Is.True, "The bootstrap commit is replaced.");
    }

    [TestCase("Shop.Orders", true)]
    [TestCase("orders_api-2", true)]
    [TestCase("my repo", false)]
    [TestCase("..", false)]
    [TestCase("", false)]
    [TestCase("a/b", false)]
    public void Repository_names_are_checked(string name, bool valid) =>
        Assert.That(RepositoryPublisher.IsValidRepositoryName(name), Is.EqualTo(valid));

    [Test]
    public async Task An_invalid_repository_name_stops_before_anything_is_created()
    {
        using FakeGitHub fake = new();
        (RepositoryPublisher publisher, ServiceGenerator generator, HttpClient http) = Create(fake);
        using (generator)
        using (http)
        {
            ServiceRequest service = new("vsca", "Shop.Orders", new Dictionary<string, string>());

            ServiceRequestException exception = (await Assert.ThrowsAsync<ServiceRequestException>(
                () => publisher.PublishAsync(new RepositoryRequest(service, "my repo", null, true), "acme", CancellationToken.None)))!;

            Assert.That(exception.Message, Does.Contain("not a valid repository name"));
        }

        Assert.That(fake.Calls, Is.Empty);
    }

    private static HttpResponseMessage Reply(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>Answers a route with each response in turn, repeating the last.</summary>
    private static Func<HttpResponseMessage> InTurn(params (HttpStatusCode Status, string Body)[] answers)
    {
        int next = 0;
        return () =>
        {
            (HttpStatusCode status, string body) = answers[Math.Min(Interlocked.Increment(ref next) - 1, answers.Length - 1)];
            return Reply(status, body);
        };
    }

    private const string NotFound = """{"message":"Not Found"}""";

    private async Task WriteServiceAsync()
    {
        await File.WriteAllTextAsync(Path.Combine(folder, "catalog-info.yaml"), "kind: Component\n");
        await File.WriteAllTextAsync(Path.Combine(folder, "README.md"), "# Orders\n");
        await File.WriteAllBytesAsync(Path.Combine(folder, "icon.png"), [0x89, 0x00]);
    }

    private async Task<(int Files, string Commit)> PushAsync(FakeGitHub fake, InstantTime time, bool started = false)
    {
        (RepositoryPublisher publisher, ServiceGenerator generator, HttpClient http) = Create(fake, time);
        using (generator)
        using (http)
        {
            return await publisher.PushAsync(Orders, folder, "Create Orders", CancellationToken.None, started);
        }
    }

    [Test]
    public async Task A_tree_GitHub_cannot_find_yet_is_created_again_after_a_wait()
    {
        await WriteServiceAsync();
        using FakeGitHub fake = PushRoutes()
            .Route($"POST {Repo}/git/trees", InTurn((HttpStatusCode.NotFound, NotFound), (HttpStatusCode.NotFound, NotFound), (HttpStatusCode.Created, """{"sha":"tree1"}""")));
        InstantTime time = new();

        (int files, string commit) = await PushAsync(fake, time);

        Assert.That((files, commit), Is.EqualTo((3, "commit1")));
        Assert.That(fake.Calls.Count(call => call.Path.EndsWith("/git/trees", StringComparison.Ordinal)), Is.EqualTo(3));
        Assert.That(fake.Calls.Count(call => call.Path.EndsWith("/git/commits", StringComparison.Ordinal)), Is.EqualTo(1), "One commit.");
        Assert.That(time.Waits, Has.Count.EqualTo(2));
        Assert.That(time.Waits[0], Is.InRange(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(0.625)));
        Assert.That(time.Waits[1], Is.InRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1.25)));
    }

    [Test]
    public async Task A_blob_refused_while_the_repository_settles_is_uploaded_again()
    {
        await WriteServiceAsync();
        using FakeGitHub fake = PushRoutes()
            .Route($"POST {Repo}/git/blobs", InTurn((HttpStatusCode.Conflict, """{"message":"Git Repository is empty."}"""), (HttpStatusCode.Created, """{"sha":"blob1"}""")));

        (int files, _) = await PushAsync(fake, new InstantTime());

        Assert.That(files, Is.EqualTo(3));
        Assert.That(fake.Calls.Count(call => call.Path.EndsWith("/git/blobs", StringComparison.Ordinal)), Is.EqualTo(2));
    }

    [Test]
    public async Task A_step_that_keeps_failing_gives_up_after_about_thirty_seconds()
    {
        await WriteServiceAsync();
        using FakeGitHub fake = PushRoutes().Route($"POST {Repo}/git/trees", InTurn((HttpStatusCode.NotFound, NotFound)));
        InstantTime time = new();

        GitHubApiException exception = (await Assert.ThrowsAsync<GitHubApiException>(() => PushAsync(fake, time)))!;

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(time.Waits, Has.Count.EqualTo(RepositoryPublisher.RetryDelays.Length));
        Assert.That(time.Waits.Aggregate(TimeSpan.Zero, (sum, wait) => sum + wait), Is.InRange(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(40)));
        Assert.That(fake.Calls.Any(call => call.Path.EndsWith("/git/commits", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public async Task Other_refusals_are_not_retried()
    {
        await WriteServiceAsync();
        using FakeGitHub fake = PushRoutes().Answer(HttpMethod.Post, $"{Repo}/git/trees", """{"message":"Invalid tree"}""", HttpStatusCode.UnprocessableEntity);
        InstantTime time = new();

        Assert.That(await Assert.ThrowsAsync<GitHubApiException>(() => PushAsync(fake, time)), Has.Property("StatusCode").EqualTo(HttpStatusCode.UnprocessableEntity));
        Assert.That(time.Waits, Is.Empty);
    }

    [Test]
    public async Task A_repository_that_already_has_its_first_file_is_not_written_to_again()
    {
        await WriteServiceAsync();
        using FakeGitHub fake = PushRoutes();

        await PushAsync(fake, new InstantTime(), started: true);

        Assert.That(fake.Calls.Any(call => call.Method == HttpMethod.Put), Is.False);
        Assert.That(fake.Calls[^1].Method, Is.EqualTo(HttpMethod.Patch));
    }

    [TestCase("""[{"name":"catalog-info.yaml","type":"file"}]""", HttpStatusCode.OK, false)]
    [TestCase("""{"message":"This repository is empty."}""", HttpStatusCode.NotFound, true)]
    public async Task Creating_a_repository_again_finishes_one_a_failed_push_left_behind(string root, HttpStatusCode rootStatus, bool empty)
    {
        using FakeGitHub fake = PushRoutes()
            .Answer(HttpMethod.Post, "/user/repos", """{"message":"Repository creation failed.","errors":[{"message":"name already exists on this account"}]}""", HttpStatusCode.UnprocessableEntity)
            .Json("/repos/acme/orders", FakeGitHub.Repository("orders"))
            .Route($"{Repo}/contents/", () => Reply(rootStatus, root));
        (RepositoryPublisher publisher, ServiceGenerator generator, HttpClient http) = Create(fake);
        using (generator)
        using (http)
        {
            ServiceRequest service = new("vsca", "Acme.Orders", new Dictionary<string, string>());

            PublishedRepository published = await publisher.PublishAsync(new RepositoryRequest(service, "orders", null, true), "acme", CancellationToken.None);

            Assert.That(published.Repository.FullName, Is.EqualTo("acme/orders"));
            Assert.That(published.Commit, Is.EqualTo("commit1"));
        }

        Assert.That(fake.Calls.Any(call => call.Method == HttpMethod.Put), Is.EqualTo(empty), "The first file is written only when the repository is empty.");
    }

    [Test]
    public async Task A_repository_with_other_files_is_left_alone()
    {
        using FakeGitHub fake = new FakeGitHub()
            .Answer(HttpMethod.Post, "/user/repos", """{"message":"Repository creation failed."}""", HttpStatusCode.UnprocessableEntity)
            .Json("/repos/acme/orders", FakeGitHub.Repository("orders"))
            .Json($"{Repo}/contents/", """[{"name":"catalog-info.yaml"},{"name":"src"}]""");
        (RepositoryPublisher publisher, ServiceGenerator generator, HttpClient http) = Create(fake);
        using (generator)
        using (http)
        {
            ServiceRequest service = new("vsca", "Acme.Orders", new Dictionary<string, string>());

            ServiceRequestException exception = (await Assert.ThrowsAsync<ServiceRequestException>(
                () => publisher.PublishAsync(new RepositoryRequest(service, "orders", null, true), "acme", CancellationToken.None)))!;

            Assert.That(exception.Message, Does.Contain("may already exist"));
        }

        Assert.That(fake.Calls.Where(call => call.Method != HttpMethod.Get).Select(call => call.Path), Is.EqualTo(new[] { "/user/repos" }));
    }
}

/// <summary>A clock whose waits end at once, and that records how long each was.</summary>
internal sealed class InstantTime : TimeProvider
{
    public List<TimeSpan> Waits { get; } = [];

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        lock (Waits)
        {
            Waits.Add(dueTime);
        }

        ThreadPool.QueueUserWorkItem(_ => callback(state));
        return new Stopped();
    }

    private sealed class Stopped : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
