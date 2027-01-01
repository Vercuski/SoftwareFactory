using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Factory.Cli.Tests;
using Factory.Core;
using Factory.Core.Registration;
using Factory.Portal.Catalog;
using Factory.Portal.Creation;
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
    private const string CatalogFile = Repo + "/contents/src/Factory.Core/templates.json";
    private const string Address = "https://www.nuget.org/packages/Acme.Hexagonal";

    private static readonly TemplateRequest Hexagonal = new("Hexagonal", "Ports and adapters.", Address, "");

    internal static FakeGitHub Gallery(byte[] package) => new FakeGitHub()
        .Json("/v3/registration5-gz-semver2/acme.hexagonal/index.json", """{"items":[{"@id":"x","items":[{"catalogEntry":{"id":"Acme.Hexagonal","version":"1.2.0","listed":true}}]}]}""")
        .Route("/v3-flatcontainer/acme.hexagonal/1.2.0/acme.hexagonal.1.2.0.nupkg", () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(package) });

    private static string Contents(string text) =>
        JsonSerializer.Serialize(new { content = Convert.ToBase64String(Encoding.UTF8.GetBytes(text), Base64FormattingOptions.InsertLineBreaks), sha = "file1" });

    private static FakeGitHub Factory(string? catalog = null) => new FakeGitHub()
        .Json(Repo, FakeGitHub.Repository("SoftwareFactory", "Vercuski"))
        .Json($"{Repo}/tags?per_page=100", """[{"name":"v1.3.1"},{"name":"v1.3.0"}]""")
        .Json($"{Repo}/git/ref/heads/main", """{"object":{"sha":"head1"}}""")
        .Json($"{CatalogFile}?ref=head1", Contents(catalog ?? SampleStyles.Catalog.ToJson()))
        .Answer(HttpMethod.Post, $"{Repo}/git/refs", "{}")
        .Answer(HttpMethod.Put, CatalogFile, "{}", HttpStatusCode.OK)
        .Answer(HttpMethod.Post, $"{Repo}/pulls", """{"number":40,"html_url":"https://github.com/Vercuski/SoftwareFactory/pull/40"}""");

    private static async Task<T> WithRegistrarAsync<T>(FakeGitHub gallery, FakeGitHub github, Func<TemplateRegistrar, Task<T>> use)
    {
        IOptions<PortalOptions> options = Options.Create(new PortalOptions { GitHub = new GitHubOptions { Owner = "acme" } });
        using HttpClient nuget = new(gallery);
        using HttpClient api = new(github);
        GitHubClient.Configure(api, options.Value.GitHub);
        StyleCatalog styles = SampleStyles.Catalog;
        using ServiceGenerator generator = new(styles, NullLogger<ServiceGenerator>.Instance);
        return await use(new TemplateRegistrar(new NuGetGallery(nuget), generator, new GitHubClient(api, options), styles, options, new InstantTime()));
    }

    private static JsonElement Body(FakeGitHub github, HttpMethod method, string path) =>
        JsonElement.Parse(github.Calls.Last(call => call.Method == method && call.Path == path).Body!);

    [Test]
    public async Task A_new_template_is_proposed_in_a_pull_request_that_only_adds_its_entry()
    {
        using FakeGitHub gallery = Gallery(TemplatePackage.Pack());
        using FakeGitHub github = Factory();

        (TemplateRegistration registration, GitHubPullRequest opened) = await WithRegistrarAsync(gallery, github, async registrar =>
        {
            TemplateRegistration checkedForm = await registrar.InspectAsync(Hexagonal, null, CancellationToken.None);
            return (checkedForm, await registrar.ProposeAsync(checkedForm, CancellationToken.None));
        });

        StyleCatalog before = SampleStyles.Catalog;
        JsonElement file = Body(github, HttpMethod.Put, CatalogFile);
        StyleCatalog after = StyleCatalog.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(file.GetProperty("content").GetString()!)));
        JsonElement pull = Body(github, HttpMethod.Post, $"{Repo}/pulls");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(opened.Number, Is.EqualTo(40));
            Assert.That(registration.CanRegister, Is.True);
            Assert.That(after.Styles, Has.Count.EqualTo(before.Styles.Count + 1));
            Assert.That(after.Styles[^1], Has.Property("Key").EqualTo("hexagonal").And.Property("Version").EqualTo("1.2.0"));
            Assert.That(after.ToJson(), Does.StartWith(before.ToJson()[..^"\n  ]\n}\n".Length]));
            Assert.That(file.GetProperty("sha").GetString(), Is.EqualTo("file1"), "GitHub refuses the write if the file changed.");
            Assert.That(file.GetProperty("branch").GetString(), Is.EqualTo("templates/hexagonal-1.2.0"));
            Assert.That(Body(github, HttpMethod.Post, $"{Repo}/git/refs").GetProperty("ref").GetString(), Is.EqualTo("refs/heads/templates/hexagonal-1.2.0"));
            Assert.That(pull.GetProperty("base").GetString(), Is.EqualTo("main"));
            Assert.That(pull.GetProperty("body").GetString(), Does.Contain("Spec Kit preset").And.Contain("Recommended changes"));
        }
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
    public async Task A_template_with_required_changes_is_never_proposed()
    {
        using FakeGitHub gallery = Gallery(TemplatePackage.Pack(("content/.template.config/template.json", TemplatePackage.TemplateJson(sourceName: "null"))));
        using FakeGitHub github = Factory();

        await WithRegistrarAsync(gallery, github, async registrar =>
        {
            TemplateRegistration registration = await registrar.InspectAsync(Hexagonal, "acme", CancellationToken.None);
            Assert.That(registration.CanRegister, Is.False);
            Assert.That(async () => await registrar.ProposeAsync(registration, CancellationToken.None), Throws.TypeOf<RegistrationException>());
            return true;
        });

        Assert.That(github.Calls.Where(call => call.Method != HttpMethod.Get), Is.Empty);
    }

    [Test]
    public async Task Registering_what_is_there_already_opens_nothing()
    {
        using FakeGitHub gallery = Gallery(TemplatePackage.Pack());
        using FakeGitHub first = Factory();
        string catalog = await WithRegistrarAsync(gallery, first, async registrar =>
        {
            await registrar.ProposeAsync(await registrar.InspectAsync(Hexagonal, null, CancellationToken.None), CancellationToken.None);
            return Encoding.UTF8.GetString(Convert.FromBase64String(Body(first, HttpMethod.Put, CatalogFile).GetProperty("content").GetString()!));
        });
        using FakeGitHub again = Gallery(TemplatePackage.Pack());
        using FakeGitHub second = Factory(catalog);

        await WithRegistrarAsync(again, second, async registrar =>
        {
            TemplateRegistration registration = await registrar.InspectAsync(Hexagonal, null, CancellationToken.None);
            Assert.That(async () => await registrar.ProposeAsync(registration, CancellationToken.None), Throws.TypeOf<RegistrationException>().With.Message.Contains("already registered"));
            return true;
        });

        Assert.That(second.Calls.Where(call => call.Method != HttpMethod.Get), Is.Empty);
    }

    [TestCase("""[{"number":39,"html_url":"https://github.com/Vercuski/SoftwareFactory/pull/39"}]""", 39)]
    [TestCase("[]", 40)]
    public async Task A_branch_that_exists_leads_to_its_pull_request_or_a_new_branch(string pulls, int expected)
    {
        using FakeGitHub gallery = Gallery(TemplatePackage.Pack());
        int branches = 0;
        using FakeGitHub github = Factory()
            .Json($"{Repo}/pulls?state=open&head=Vercuski%3Atemplates%2Fhexagonal-1.2.0", pulls)
            .Route($"POST {Repo}/git/refs", () => new HttpResponseMessage(branches++ == 0 ? HttpStatusCode.UnprocessableEntity : HttpStatusCode.Created) { Content = new StringContent("{}") });

        GitHubPullRequest opened = await WithRegistrarAsync(gallery, github, async registrar =>
            await registrar.ProposeAsync(await registrar.InspectAsync(Hexagonal, null, CancellationToken.None), CancellationToken.None));

        Assert.That(opened.Number, Is.EqualTo(expected));
    }

    private static WebApplicationFactory<Program> Portal(FakeGitHub github, FakeGitHub gallery) =>
        PortalPagesTests.Portal(github).WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddHttpClient<NuGetGallery>().ConfigurePrimaryHttpMessageHandler(() => gallery)));

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, params (string Name, string Value)[] fields)
    {
        string page = await client.GetStringAsync(new Uri("/templates/register", UriKind.Relative));
        string token = Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        using FormUrlEncodedContent form = new(fields.Append(("__RequestVerificationToken", token)).Select(field => KeyValuePair.Create(field.Item1, field.Item2)));
        return await client.PostAsync(new Uri(path, UriKind.Relative), form);
    }

    [Test]
    public async Task The_form_leads_to_a_report_and_without_sign_in_to_no_pull_request()
    {
        using FakeGitHub gallery = Gallery(TemplatePackage.Pack());
        using FakeGitHub github = PortalPagesTests.Acme();
        using WebApplicationFactory<Program> portal = Portal(github, gallery);
        using HttpClient client = portal.CreateClient();

        using HttpResponseMessage response = await PostAsync(client, "/templates/inspect", ("name", "Hex <b>"), ("description", "Ports."), ("package", Address), ("key", ""));
        string page = await response.Content.ReadAsStringAsync();
        string id = response.RequestMessage!.RequestUri!.Segments[^1];
        using HttpResponseMessage proposed = await PostAsync(client, "/templates/propose", ("report", id));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page, Does.Contain("Acme.Hexagonal 1.2.0").And.Contain("The factory can use this template").And.Contain("nobody is signed in"));
            Assert.That(page, Does.Not.Contain("Hex <b>").And.Not.Contain("Open pull request</button>"));
            Assert.That(await proposed.Content.ReadAsStringAsync(), Does.Contain("needs GitHub sign-in"));
            Assert.That(github.Calls.Where(call => call.Method != HttpMethod.Get), Is.Empty);
        }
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
    public async Task A_merged_registration_shows_up_on_the_create_page_and_an_unreadable_catalog_is_said_to_be()
    {
        string merged = SampleStyles.Catalog.With(new Style("hexagonal", "Hexagonal", "Ports.", "Acme.Hexagonal", "1.2.0", "hexagonal", [])).ToJson();
        using FakeGitHub gallery = new();
        using FakeGitHub github = PortalPagesTests.Acme();
        using WebApplicationFactory<Program> portal = Portal(github, gallery);
        using HttpClient client = portal.CreateClient();

        github.Route("/repos/Vercuski/SoftwareFactory/contents/src/Factory.Core/templates.json", () => new HttpResponseMessage(HttpStatusCode.NotFound));
        string before = await client.GetStringAsync(new Uri("/create", UriKind.Relative));
        github.File("Vercuski/SoftwareFactory", "src/Factory.Core/templates.json", merged);
        string cached = await client.GetStringAsync(new Uri("/create", UriKind.Relative));
        using HttpResponseMessage refresh = await client.GetAsync(new Uri("/refresh?to=/create", UriKind.Relative));
        string after = await refresh.Content.ReadAsStringAsync();
        string form = await client.GetStringAsync(new Uri("/create/hexagonal", UriKind.Relative));
        github.Route("/repos/Vercuski/SoftwareFactory/contents/src/Factory.Core/templates.json", () => new HttpResponseMessage(HttpStatusCode.NotFound));
        using HttpResponseMessage lost = await client.GetAsync(new Uri("/refresh?to=/create", UriKind.Relative));
        string kept = await lost.Content.ReadAsStringAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Does.Contain("could not be read").And.Not.Contain("Use hexagonal"));
            Assert.That(cached, Does.Not.Contain("Use hexagonal"));
            Assert.That(after, Does.Contain("Use hexagonal").And.Not.Contain("could not be read"));
            Assert.That(form, Does.Contain("Create a hexagonal service"));
            Assert.That(kept, Does.Contain("could not be read").And.Contain("Use vsca").And.Contain("Use hexagonal"), "The last catalog that could be read stays.");
        }
    }

    [Test]
    public async Task With_nothing_registered_the_pages_lead_to_the_form_and_services_are_still_listed()
    {
        using FakeGitHub gallery = new();
        using FakeGitHub github = PortalPagesTests.Acme().File("Vercuski/SoftwareFactory", "src/Factory.Core/templates.json", "{ \"styles\": [] }");
        using WebApplicationFactory<Program> portal = Portal(github, gallery);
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
    public async Task The_first_template_is_proposed_to_an_empty_catalog()
    {
        using FakeGitHub gallery = Gallery(TemplatePackage.Pack());
        using FakeGitHub github = Factory("{\n  \"styles\": []\n}\n");

        await WithRegistrarAsync(gallery, github, async registrar =>
            await registrar.ProposeAsync(await registrar.InspectAsync(Hexagonal, null, CancellationToken.None), CancellationToken.None));

        string written = Encoding.UTF8.GetString(Convert.FromBase64String(Body(github, HttpMethod.Put, CatalogFile).GetProperty("content").GetString()!));
        Assert.That(StyleCatalog.Parse(written).Styles.Select(style => style.Key), Is.EqualTo(new[] { "hexagonal" }));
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

    [TestCaseSource(typeof(SampleStyles), nameof(SampleStyles.SampleAndShipped))]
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
