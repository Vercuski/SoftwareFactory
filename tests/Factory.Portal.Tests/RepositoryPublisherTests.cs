using System.Net;
using System.Text;
using System.Text.Json;
using Factory.Core;
using Factory.Portal.Creation;
using Factory.Portal.GitHub;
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

    private static (RepositoryPublisher Publisher, ServiceGenerator Generator, HttpClient Http) Create(FakeGitHub fake)
    {
        PortalOptions options = new() { GitHub = new GitHubOptions { Owner = "acme" } };
        HttpClient http = new(fake);
        GitHubClient.Configure(http, options.GitHub);
        StyleCatalog styles = StyleCatalog.Load();
        ServiceGenerator generator = new(styles, NullLogger<ServiceGenerator>.Instance);
        return (new RepositoryPublisher(generator, new GitHubClient(http, Options.Create(options)), styles, Options.Create(options)), generator, http);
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
}
