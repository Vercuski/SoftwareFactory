using System.Net;
using Factory.Core;
using Factory.Portal.Database;
using Factory.Portal.GitHub;
using Factory.Tests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Factory.Portal.Tests;

// The pages, rendered by the real app against a fake GitHub. Creating a service is not run here: it downloads
// a template pack and runs `dotnet new`, which eng/verify-templates.ps1 and the CLI already cover.
[TestFixture]
internal sealed class PortalPagesTests
{
    private const string OrdersCatalogInfo = """
        apiVersion: backstage.io/v1alpha1
        kind: Component
        metadata:
          name: acme-orders
          title: Acme.Orders
          description: Takes orders.
          annotations:
            vercuski.dev/factory-style: vsca
            vercuski.dev/template-version: "1.0.0.0"
        spec:
          type: service
          lifecycle: production
          owner: group:default/shop
        """;

    private FakeGitHub fake = null!;
    private WebApplicationFactory<Program> factory = null!;

    internal static FakeGitHub Acme() => new FakeGitHub()
            .Json("/users/acme/repos?type=owner&per_page=100", $"[{FakeGitHub.Repository("orders")},{FakeGitHub.Repository("notes")},{FakeGitHub.Repository("old", archived: true)}]")
            .Json("/repos/acme/orders", FakeGitHub.Repository("orders"))
            .File("acme/orders", "catalog-info.yaml", OrdersCatalogInfo)
            .File("acme/orders", "AGENTS.md", "# Agents")
            .File("acme/orders", ".trivyignore", "CVE-2026-1 exp:2020-01-01\n")
            .File("Vercuski/SoftwareFactory", "src/Factory.Core/templates.json", SampleStyles.Catalog.ToJson())
            .Json("/repos/Vercuski/SoftwareFactory/tags?per_page=100", """[{"name":"v1.2.1"},{"name":"v1.2.0"}]""")
            .Json("/user/repos?affiliation=owner,organization_member&per_page=100", $"[{FakeGitHub.Repository("orders")},{FakeGitHub.Repository("notes")}]");

    /// <summary>The portal against <paramref name="github"/>, with the owner acme and no sign-in unless a setting adds it.</summary>
    internal static WebApplicationFactory<Program> Portal(FakeGitHub github, params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Portal:GitHub:Owner", "acme");
            builder.UseSetting("Portal:GitHub:Token", string.Empty);
            builder.UseSetting("Portal:GitHub:ClientId", string.Empty);
            builder.UseSetting("Portal:GitHub:ClientSecret", string.Empty);
            builder.UseSetting("Portal:Database:ConnectionString", FakeDatabase.ConnectionString);
            foreach ((string key, string value) in settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureServices(services =>
            {
                services.AddHttpClient<GitHubClient>().ConfigurePrimaryHttpMessageHandler(() => github);
                services.AddSingleton<IConfigurationDatabase>(new FakeDatabase());
            });
        });

    [SetUp]
    public void SetUp()
    {
        fake = Acme();
        factory = Portal(fake);
    }

    [TearDown]
    public void TearDown()
    {
        factory.Dispose();
        fake.Dispose();
    }

    [Test]
    public async Task The_catalog_lists_the_repositories_with_a_catalog_entry()
    {
        using HttpClient client = factory.CreateClient();

        string page = await client.GetStringAsync(new Uri("/", UriKind.Relative));

        Assert.That(page, Does.Contain("Acme.Orders").And.Contain("Takes orders.").And.Contain("group:default/shop"));
        Assert.That(page, Does.Contain("1 other repositories"));
        Assert.That(page, Does.Contain(">notes</a>"));
        Assert.That(page, Does.Not.Contain(">old</a>"), "Archived repositories are left out.");
        Assert.That(page, Does.Contain($"pin {SampleStyles.Catalog.Find("vsca")!.Version}"));
    }

    [Test]
    public async Task Without_a_token_the_services_page_leaves_out_scorecards()
    {
        using HttpClient client = factory.CreateClient();

        string page = await client.GetStringAsync(new Uri("/", UriKind.Relative));

        Assert.That(page, Does.Contain("Scorecards are left out here without a GitHub token"));
        Assert.That(fake.Requests, Has.None.StartsWith("/repos/acme/orders/actions"));
    }

    [Test]
    public async Task With_a_token_the_services_page_shows_each_scorecard()
    {
        using FakeGitHub github = Acme();
        using WebApplicationFactory<Program> portal = Portal(github, ("Portal:GitHub:Token", "test-token"));
        using HttpClient client = portal.CreateClient();

        string page = await client.GetStringAsync(new Uri("/", UriKind.Relative));

        // Orders: catalog and AGENTS.md pass; an old template, no CI run and no pipeline warn; an expired exception fails.
        Assert.That(page, Does.Contain("text-bg-danger").And.Contain(">2/6</span>"));
        Assert.That(page, Does.Not.Contain("Scorecards are left out"));
        Assert.That(github.Calls, Has.All.Matches<(HttpMethod, string, string?, string? Authorization)>(call => call.Authorization == "Bearer test-token"));
        Assert.That(github.Requests, Does.Contain("/user/repos?affiliation=owner,organization_member&per_page=100"), "A token lists private repositories too.");
    }

    [Test]
    public async Task Without_sign_in_a_banner_says_so_and_repositories_cannot_be_created()
    {
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        string page = await client.GetStringAsync(new Uri("/create/vsca", UriKind.Relative));
        string token = System.Text.RegularExpressions.Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        using FormUrlEncodedContent form = new(
        [
            KeyValuePair.Create("__RequestVerificationToken", token),
            KeyValuePair.Create("style", "vsca"),
            KeyValuePair.Create("name", "Acme.Orders"),
        ]);

        using HttpResponseMessage response = await client.PostAsync(new Uri("/create/repository", UriKind.Relative), form);

        Assert.That(page, Does.Contain("GitHub sign-in is not set up"));
        Assert.That(page, Does.Contain("Creating a GitHub repository for the service needs GitHub sign-in"));
        Assert.That(page, Does.Not.Contain("Create repository</button>"));
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(Uri.UnescapeDataString(response.Headers.Location!.OriginalString), Does.Contain("needs GitHub sign-in"));
        Assert.That(fake.Calls.Where(call => call.Method != HttpMethod.Get), Is.Empty);
    }

    [Test]
    public async Task A_service_page_shows_its_scorecard()
    {
        using HttpClient client = factory.CreateClient();

        string page = WebUtility.HtmlDecode(await client.GetStringAsync(new Uri("/services/orders", UriKind.Relative)));

        Assert.That(page, Does.Contain("Scorecard"));
        foreach (string check in Scorecards.Scorecard.CheckNames)
        {
            Assert.That(page, Does.Contain(check));
        }

        Assert.That(page, Does.Contain("Expired exceptions: CVE-2026-1 (2020-01-01)"));
        Assert.That(page, Does.Contain("There is no .github/workflows/pipeline.yml"));
        Assert.That(page, Does.Contain("AGENTS.md is there"));
    }

    [Test]
    public async Task GitHub_is_read_once_until_the_cache_runs_out_or_is_refreshed()
    {
        using HttpClient client = factory.CreateClient();
        await client.GetStringAsync(new Uri("/", UriKind.Relative));
        await client.GetStringAsync(new Uri("/", UriKind.Relative));
        int listed = fake.Requests.Count(request => request.StartsWith("/users/acme/repos", StringComparison.Ordinal));

        using HttpResponseMessage refresh = await client.GetAsync(new Uri("/refresh?to=//evil.example", UriKind.Relative));
        await client.GetStringAsync(new Uri("/", UriKind.Relative));

        Assert.That(listed, Is.EqualTo(1));
        Assert.That(fake.Requests.Count(request => request.StartsWith("/users/acme/repos", StringComparison.Ordinal)), Is.EqualTo(2));
        Assert.That(refresh.RequestMessage!.RequestUri!.AbsolutePath, Is.EqualTo("/"), "Only a local path is followed.");
    }

    [Test]
    public async Task An_unknown_repository_is_said_to_be_missing()
    {
        using HttpClient client = factory.CreateClient();

        string page = await client.GetStringAsync(new Uri("/services/nothing", UriKind.Relative));

        Assert.That(page, Does.Contain("There is no repository named nothing."));
    }

    [TestCase("vsca")]
    [TestCase("onion")]
    [TestCase("eda")]
    public async Task The_create_form_offers_each_option_of_the_style(string key)
    {
        using HttpClient client = factory.CreateClient();
        Style style = SampleStyles.Catalog.Find(key)!;

        string page = await client.GetStringAsync(new Uri($"/create/{key}", UriKind.Relative));

        Assert.That(page, Does.Contain("__RequestVerificationToken"));
        foreach (StyleOption option in style.Options)
        {
            Assert.That(page, Does.Contain($"name=\"option:{option.Name.TrimStart('-')}\""));
        }
    }

    [Test]
    public async Task Creating_without_the_form_token_is_refused()
    {
        using HttpClient client = factory.CreateClient();
        using FormUrlEncodedContent form = new([KeyValuePair.Create("style", "vsca"), KeyValuePair.Create("name", "Acme.Orders")]);

        using HttpResponseMessage response = await client.PostAsync(new Uri("/create", UriKind.Relative), form);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task An_invalid_name_goes_back_to_the_form_with_the_reason()
    {
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        string page = await client.GetStringAsync(new Uri("/create/vsca", UriKind.Relative));
        string token = System.Text.RegularExpressions.Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        using FormUrlEncodedContent form = new(
        [
            KeyValuePair.Create("__RequestVerificationToken", token),
            KeyValuePair.Create("style", "vsca"),
            KeyValuePair.Create("name", "1 bad"),
        ]);

        using HttpResponseMessage response = await client.PostAsync(new Uri("/create", UriKind.Relative), form);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location?.OriginalString, Does.StartWith("/create/vsca?name=1%20bad&error="));
    }
}
