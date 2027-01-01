using System.Net;
using System.Text.RegularExpressions;
using Factory.Cli.Tests;
using Factory.Core;
using Factory.Core.Registration;
using Factory.Portal.Creation;
using Factory.Portal.Database;
using Factory.Portal.GitHub;
using Factory.Portal.Registration;
using Factory.Tests;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Factory.Portal.Tests;

// Registering a template, against a fake nuget.org and a fake GitHub. Without a signed-in user the portal does not
// create a service from the package, so only the last test runs `dotnet new`, on the factory's own templates.
[TestFixture]
internal sealed class TemplateRegistrationTests
{
    private const string Repo = "/repos/Vercuski/SoftwareFactory";
    private const string Address = "https://www.nuget.org/packages/Acme.Hexagonal";

    private static readonly TemplateRequest Hexagonal = new("Hexagonal", "Ports and adapters.", Address, "");

    internal static FakeGitHub Gallery(byte[] package) => new FakeGitHub()
        .Json("/v3/registration5-gz-semver2/acme.hexagonal/index.json", """{"items":[{"@id":"x","items":[{"catalogEntry":{"id":"Acme.Hexagonal","version":"1.2.0","listed":true}}]}]}""")
        .Route("/v3-flatcontainer/acme.hexagonal/1.2.0/acme.hexagonal.1.2.0.nupkg", () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(package) });

    private static FakeGitHub Factory() => new FakeGitHub()
        .Json($"{Repo}/tags?per_page=100", """[{"name":"v1.3.1"},{"name":"v1.3.0"}]""");

    private static async Task<T> WithRegistrarAsync<T>(FakeGitHub gallery, FakeGitHub github, Func<TemplateRegistrar, Task<T>> use)
    {
        IOptions<PortalOptions> options = Options.Create(new PortalOptions { GitHub = new GitHubOptions { Owner = "acme" } });
        using HttpClient nuget = new(gallery);
        using HttpClient api = new(github);
        GitHubClient.Configure(api, options.Value.GitHub);
        StyleCatalog styles = SampleStyles.Catalog;
        using ServiceGenerator generator = new(styles, NullLogger<ServiceGenerator>.Instance);
        return await use(new TemplateRegistrar(new NuGetGallery(nuget), generator, new GitHubClient(api, options), styles, options));
    }

    [Test]
    public async Task An_older_workflow_release_and_a_missing_preset_are_recommendations()
    {
        using FakeGitHub gallery = Gallery(TemplatePackage.Pack(("content/.github/workflows/pipeline.yml", "    uses: Vercuski/SoftwareFactory/.github/workflows/dotnet-ci.yml@v1.2.5\n")));
        using FakeGitHub github = Factory();

        TemplateRegistration registration = await WithRegistrarAsync(gallery, github, registrar => registrar.InspectAsync(Hexagonal, null, CancellationToken.None));

        Assert.That(
            registration.Inspection.Findings.Where(finding => finding.Level == FindingLevel.Recommended).Select(finding => finding.Check),
            Is.EqualTo(new[] { "Factory workflows", "Spec Kit preset" }));
        Assert.That(registration.CanRegister, Is.True);
    }

    [Test]
    public async Task Without_sign_in_a_template_that_runs_something_is_refused()
    {
        using FakeGitHub gallery = Gallery(TemplatePackage.Pack(("content/.template.config/template.json", TemplatePackage.TemplateJson(
            extra: "\"postActions\": [ { \"actionId\": \"210D431B-A78B-4D2F-B762-4ED3E3EA9025\" } ],"))));
        using FakeGitHub github = Factory();

        (TemplateRegistration anonymous, TemplateRegistration signedIn) = await WithRegistrarAsync(gallery, github, async registrar =>
            (await registrar.InspectAsync(Hexagonal, null, CancellationToken.None), await registrar.InspectAsync(Hexagonal, "octocat", CancellationToken.None)));

        Assert.That(anonymous.CanRegister, Is.False);
        Assert.That(signedIn.CanRegister, Is.True);
    }

    private static WebApplicationFactory<Program> Portal(FakeGitHub github, FakeGitHub gallery, FakeDatabase? database = null) =>
        PortalPagesTests.Portal(github).WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddHttpClient<NuGetGallery>().ConfigurePrimaryHttpMessageHandler(() => gallery);
            services.AddSingleton<IConfigurationDatabase>(database ?? FakeDatabase.WithSamples());
        }));

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, params (string Name, string Value)[] fields)
    {
        string page = await client.GetStringAsync(new Uri("/templates/register", UriKind.Relative));
        string token = Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        using FormUrlEncodedContent form = new(fields.Append(("__RequestVerificationToken", token)).Select(field => KeyValuePair.Create(field.Item1, field.Item2)));
        return await client.PostAsync(new Uri(path, UriKind.Relative), form);
    }

    [Test]
    public async Task From_an_empty_factory_a_template_is_registered_used_and_removed_without_a_pull_request()
    {
        FakeDatabase database = new();
        using FakeGitHub gallery = Gallery(TemplatePackage.Pack());
        using FakeGitHub github = PortalPagesTests.Acme();
        using WebApplicationFactory<Program> portal = Portal(github, gallery, database);
        using HttpClient client = portal.CreateClient();
        Uri catalog = new(LiveStyleCatalog.PortalPath, UriKind.Relative);

        string nothing = await client.GetStringAsync(catalog);
        using HttpResponseMessage response = await PostAsync(client, "/templates/inspect", ("name", "Hex <b>"), ("description", "Ports."), ("package", Address), ("key", ""));
        string report = await response.Content.ReadAsStringAsync();
        bool early = database.Styles.Count > 0;
        string id = response.RequestMessage!.RequestUri!.Segments[^1];
        using HttpResponseMessage saved = await PostAsync(client, "/templates/save", ("report", id));
        string savedPage = await saved.Content.ReadAsStringAsync();
        string create = await client.GetStringAsync(new Uri("/create", UriKind.Relative));
        string served = await client.GetStringAsync(catalog);
        using HttpResponseMessage removed = await PostAsync(client, "/templates/remove", ("key", "hexagonal"));
        string removedPage = await removed.Content.ReadAsStringAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(StyleCatalog.Parse(nothing).Styles, Is.Empty);
            Assert.That(report, Does.Contain("Acme.Hexagonal 1.2.0").And.Contain("The factory can use this template").And.Contain("Register the template</button>"));
            Assert.That(report, Does.Not.Contain("Hex <b>"));
            Assert.That(early, Is.False, "Checking a package registers nothing.");
            Assert.That(savedPage, Does.Contain("is registered, with its settings"));
            Assert.That(create, Does.Contain("Use hexagonal"));
            Assert.That(StyleCatalog.Parse(served).Find("hexagonal"), Has.Property("Version").EqualTo("1.2.0").And.Property("Name").EqualTo("Hex <b>"));
            Assert.That(removedPage, Does.Contain("None is registered yet."));
            Assert.That(StyleCatalog.Parse(await client.GetStringAsync(catalog)).Styles, Is.Empty);
            Assert.That(github.Calls.Where(call => call.Method != HttpMethod.Get), Is.Empty);
        }
    }

    [Test]
    public async Task A_key_taken_since_the_check_is_refused()
    {
        FakeDatabase database = new();
        using FakeGitHub gallery = Gallery(TemplatePackage.Pack());
        using FakeGitHub github = PortalPagesTests.Acme();
        using WebApplicationFactory<Program> portal = Portal(github, gallery, database);
        using HttpClient client = portal.CreateClient();
        using HttpResponseMessage response = await PostAsync(client, "/templates/inspect", ("name", "Hex"), ("description", "Ports."), ("package", Address), ("key", ""));
        database.Styles.Add(new Style("hexagonal", "Other", "Other.", "Acme.Other", "1", "other", []));

        using HttpResponseMessage saved = await PostAsync(client, "/templates/save", ("report", response.RequestMessage!.RequestUri!.Segments[^1]));

        Assert.That(await saved.Content.ReadAsStringAsync(), Does.Contain("The template was not saved."));
        Assert.That(database.Styles.Single().PackageId, Is.EqualTo("Acme.Other"));
    }

    [Test]
    public async Task A_wrong_address_goes_back_to_the_form_with_what_was_entered()
    {
        using FakeGitHub gallery = new();
        using FakeGitHub github = PortalPagesTests.Acme();
        using WebApplicationFactory<Program> portal = Portal(github, gallery);
        using HttpClient client = portal.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, "/templates/inspect", ("name", "Hexagonal"), ("description", "Ports."), ("package", "https://evil.example/x"));
        string page = await response.Content.ReadAsStringAsync();

        Assert.That(page, Does.Contain("Enter the address of a package on nuget.org").And.Contain("value=\"Hexagonal\"").And.Contain("https://evil.example/x"));
        Assert.That(gallery.Requests, Is.Empty);
    }

    [Test]
    public async Task Templates_that_cannot_be_read_are_said_to_be_and_the_last_ones_stay()
    {
        FakeDatabase database = FakeDatabase.WithSamples();
        using FakeGitHub gallery = new();
        using FakeGitHub github = PortalPagesTests.Acme();
        using WebApplicationFactory<Program> portal = Portal(github, gallery, database);
        using HttpClient client = portal.CreateClient();
        await client.GetStringAsync(new Uri("/create", UriKind.Relative));

        database.Problem = "SQL Server is down.";
        using HttpResponseMessage lost = await client.GetAsync(new Uri("/refresh?to=/create", UriKind.Relative));

        Assert.That(await lost.Content.ReadAsStringAsync(), Does.Contain("could not be read").And.Contain("SQL Server is down.").And.Contain("Use vsca"));
    }

    [Test]
    public async Task The_catalog_is_not_served_as_empty_before_the_database_can_be_read()
    {
        FakeDatabase database = FakeDatabase.WithSamples();
        database.Problem = "SQL Server is down.";
        using FakeGitHub gallery = new();
        using FakeGitHub github = PortalPagesTests.Acme();
        using WebApplicationFactory<Program> portal = Portal(github, gallery, database);
        using HttpClient client = portal.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri(LiveStyleCatalog.PortalPath, UriKind.Relative));

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
    }

    [Test]
    public async Task With_nothing_registered_the_pages_lead_to_the_form_and_services_are_still_listed()
    {
        using FakeGitHub gallery = new();
        using FakeGitHub github = PortalPagesTests.Acme();
        using WebApplicationFactory<Program> portal = Portal(github, gallery, new FakeDatabase());
        using HttpClient client = portal.CreateClient();

        string create = await client.GetStringAsync(new Uri("/create", UriKind.Relative));
        string register = await client.GetStringAsync(new Uri("/templates/register", UriKind.Relative));
        string services = await client.GetStringAsync(new Uri("/", UriKind.Relative));
        string service = await client.GetStringAsync(new Uri("/services/orders", UriKind.Relative));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(create, Does.Contain("No template is registered yet").And.Not.Contain("could not be read").And.Not.Contain("Use vsca"));
            Assert.That(register, Does.Contain("None is registered yet."));
            Assert.That(services, Does.Contain("Acme.Orders"));
            Assert.That(service, Does.Contain("is not in the factory&#x27;s catalog"));
        }
    }

    [Test]
    public void A_report_is_shown_only_to_who_asked_for_it()
    {
        RegistrationReports reports = new(TimeProvider.System);
        TemplateRegistration registration = new(Hexagonal, "octocat", new TemplateInspection("A", "1", null, [], [], false, []), null, null);

        Guid id = reports.Add(registration);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(reports.Find(id, "OctoCat"), Is.SameAs(registration));
            Assert.That(reports.Find(id, "hubot"), Is.Null);
            Assert.That(reports.Find(id, null), Is.Null);
            Assert.That(reports.Find(Guid.NewGuid(), "octocat"), Is.Null);
        }
    }

    [TestCaseSource(typeof(SampleStyles), nameof(SampleStyles.Styles))]
    [Category("EndToEnd")]
    public async Task The_factorys_templates_create_a_service_with_every_option_given(Style style)
    {
        using ServiceGenerator generator = new(SampleStyles.Catalog, NullLogger<ServiceGenerator>.Instance);

        string? problem = await generator.ProbeAsync(style, CancellationToken.None);
        string? misspelled = await generator.ProbeAsync(style with { Options = [new StyleOption("--no-such-option", "true|false", "false")] }, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(problem, Is.Null);
            Assert.That(misspelled, Does.Contain("dotnet new failed").And.Contain("--no-such-option"));
        }
    }

    [TestCase(new[] { "Factory.Probe.slnx", "README.md" }, null)]
    [TestCase(new[] { "Factory.Probe.csproj" }, null)]
    [TestCase(new[] { "README.md" }, "no solution or project")]
    [TestCase(new[] { "Hexagonal.sln" }, "not named after")]
    [TestCase(new[] { "Factory.Probe.sln", "Factory.Probe.slnx" }, "2 solutions")]
    public void A_created_service_needs_one_thing_to_build(string[] files, string? problem)
    {
        string folder = Directory.CreateTempSubdirectory("portal-probe-").FullName;
        try
        {
            foreach (string file in files)
            {
                File.WriteAllText(Path.Combine(folder, file), string.Empty);
            }

            Assert.That(ServiceGenerator.ProblemWith(folder), problem is null ? Is.Null : Does.Contain(problem));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
