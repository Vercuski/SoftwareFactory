using System.Net;
using Factory.Core;
using Factory.Core.Registration;
using Factory.Tests;
using NUnit.Framework;

namespace Factory.Cli.Tests;

[TestFixture]
internal sealed class StyleRegistrationTests
{
    private static readonly StyleCatalog Catalog = SampleStyles.Catalog;

    private static TemplateInspection Inspected(string packageId, string shortName, params StyleOption[] options) =>
        new(packageId, "9.0.0", shortName, options, [], true, []);

    [Test]
    public void A_new_package_gets_a_key_from_its_short_name()
    {
        Style style = StyleRegistration.Create(Inspected("Acme.Hexagonal", "Hex.Arch"), " Hexagonal ", "Ports and adapters.", "", Catalog);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(style.Key, Is.EqualTo("hex-arch"));
            Assert.That(style.Name, Is.EqualTo("Hexagonal"));
            Assert.That(Catalog.With(style).Styles.Select(entry => entry.Key), Is.EqualTo(Catalog.Styles.Select(entry => entry.Key).Append("hex-arch")));
        }
    }

    [Test]
    public void A_registered_package_keeps_its_key_place_and_option_order()
    {
        Style onion = Catalog.Find("onion")!;
        StyleOption added = new("--new", "true|false", "false");
        TemplateInspection inspection = Inspected(onion.PackageId.ToUpperInvariant(), "onionarch", [added, .. onion.Options.Reverse()]);

        Style style = StyleRegistration.Create(inspection, onion.Name, onion.Description, null, Catalog);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(style.Key, Is.EqualTo("onion"));
            Assert.That(style.Options, Is.EqualTo(onion.Options.Append(added)));
            Assert.That(Catalog.With(style).Styles.Select(entry => entry.Key), Is.EqualTo(Catalog.Styles.Select(entry => entry.Key)));
            Assert.That(Catalog.With(style).Find("onion")!.Version, Is.EqualTo("9.0.0"));
        }
    }

    [TestCase("Vercuski.OnionArch.Templates", "onionarch", "registered as 'onion'")]
    [TestCase("Acme.Hexagonal", "onion", "belongs to")]
    [TestCase("Acme.Hexagonal", "ONION", "not a valid key")]
    [TestCase("Acme.Hexagonal", "../x", "not a valid key")]
    public void A_key_that_would_break_existing_services_is_refused(string package, string key, string reason) =>
        Assert.That(
            () => StyleRegistration.Create(Inspected(package, "x"), "Name", "Description", key, Catalog),
            Throws.TypeOf<RegistrationException>().With.Message.Contains(reason));

    [TestCase("", "Description")]
    [TestCase("Name", " ")]
    [TestCase("Two\nlines", "Description")]
    public void A_name_and_a_description_of_one_line_are_needed(string name, string description) =>
        Assert.That(() => StyleRegistration.Create(Inspected("Acme.Hexagonal", "x"), name, description, "", Catalog), Throws.TypeOf<RegistrationException>());

    [TestCase("https://www.nuget.org/packages/Vercuski.OnionArch.Templates/", "Vercuski.OnionArch.Templates", null)]
    [TestCase("https://www.nuget.org/packages/Vercuski.OnionArch.Templates/4.2.5", "Vercuski.OnionArch.Templates", "4.2.5")]
    [TestCase("https://nuget.org/packages/Acme/1.0.0-beta.1?x=1#readme", "Acme", "1.0.0-beta.1")]
    public void A_package_address_is_read(string address, string id, string? version) =>
        Assert.That(NuGetPackageReference.Parse(address), Is.EqualTo(new NuGetPackageReference(id, version)));

    [TestCase("http://www.nuget.org/packages/Acme")]
    [TestCase("https://www.nuget.org.evil.example/packages/Acme")]
    [TestCase("https://user@evil.example/packages/Acme")]
    [TestCase("https://www.nuget.org:8443/packages/Acme")]
    [TestCase("https://www.nuget.org/profiles/Acme")]
    [TestCase("https://www.nuget.org/packages/Ac%2Fme")]
    [TestCase("https://www.nuget.org/packages/Acme/latest")]
    [TestCase("Acme")]
    [TestCase(null)]
    public void Any_other_address_is_refused(string? address) => Assert.That(NuGetPackageReference.Parse(address), Is.Null);

    [Test]
    public void The_factorys_templates_registered_one_by_one_from_empty_get_the_keys_their_services_record()
    {
        StyleCatalog catalog = new([]);
        foreach (Style style in Catalog.Styles)
        {
            catalog = StyleCatalog.Parse(catalog.With(StyleRegistration.Create(
                new TemplateInspection(style.PackageId, style.Version, style.ShortName, style.Options, [], true, []), style.Name, style.Description, "", catalog)).ToJson());
        }

        Assert.That(catalog.ToJson(), Is.EqualTo(Catalog.ToJson()));
    }

    [TestCase("Vercuski.OnionArch.Templates", "onionarch", "registered as 'onion'")]
    [TestCase("Acme.Hexagonal", "onion", "belongs to Vercuski.OnionArch.Templates")]
    [TestCase("Vercuski.EventDriven.Templates", "vsca", "registered as 'eda'")]
    [TestCase("Acme.Services", "microservice", "belongs to Vercuski.Microservice.Templates")]
    public void A_key_that_services_record_is_kept_for_its_package_when_nothing_is_registered(string package, string key, string reason) =>
        Assert.That(
            () => StyleRegistration.Create(Inspected(package, "x"), "Name", "Description", key, new StyleCatalog([])),
            Throws.TypeOf<RegistrationException>().With.Message.Contains(reason));

    [Test]
    public void An_empty_catalog_is_valid_and_says_what_to_do()
    {
        StyleCatalog empty = StyleCatalog.Parse("{\"styles\":[]}");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(empty.Styles, Is.Empty);
            Assert.That(empty.ToJson(), Is.EqualTo("{\n  \"styles\": []\n}\n"));
            Assert.That((CommandLine.Parse(["new", "Orders"], empty) as InvalidCommand)?.Message, Does.Contain("No template is registered yet"));
            Assert.That((CommandLine.Parse(["new", "Orders", "--style", "vsca"], empty) as InvalidCommand)?.Message, Does.Contain("No template is registered yet"));
        }
    }

    [Test]
    public void A_style_with_no_options_and_quotes_in_its_text_survives_a_round_trip()
    {
        StyleCatalog catalog = Catalog.With(new Style("x", "A \"b\" + ü", "d\\e", "P", "1", "x", []));

        Assert.That(StyleCatalog.Parse(catalog.ToJson()).Find("x"), Has.Property("Name").EqualTo("A \"b\" + ü").And.Property("Description").EqualTo("d\\e"));
    }

    [TestCase("")]
    [TestCase("null")]
    [TestCase("{}")]
    [TestCase("{\"styles\":[{\"key\":\"x\"}]}")]
    [TestCase("<html>")]
    public void A_broken_catalog_is_refused(string json) => Assert.That(() => StyleCatalog.Parse(json), Throws.TypeOf<FormatException>());

    [Test]
    public async Task The_portals_catalog_is_used_and_an_empty_one_says_why_it_could_not_be_read()
    {
        string json = Catalog.With(new Style("new", "New", "New.", "Acme", "1.0.0", "new", [])).ToJson();
        using HttpClient good = new(new Answers(address => address == LiveStyleCatalog.DefaultAddress ? json : null));
        using HttpClient anywhere = new(new Answers(_ => json));
        using HttpClient broken = new(new Answers(_ => "<html>"));
        using HttpClient missing = new(new Answers(_ => null));

        LoadedCatalog live = await LiveStyleCatalog.LoadAsync(null, good, CancellationToken.None);
        LoadedCatalog secure = await LiveStyleCatalog.LoadAsync("https://portal.test/templates/catalog.json", anywhere, CancellationToken.None);
        LoadedCatalog insecure = await LiveStyleCatalog.LoadAsync("http://portal.test/templates/catalog.json", anywhere, CancellationToken.None);
        LoadedCatalog unreadable = await LiveStyleCatalog.LoadAsync(null, broken, CancellationToken.None);
        LoadedCatalog absent = await LiveStyleCatalog.LoadAsync(null, missing, CancellationToken.None);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(live.Catalog.Find("new"), Is.Not.Null);
            Assert.That(live.Problem, Is.Null);
            Assert.That(secure.Catalog.Find("new"), Is.Not.Null);
            Assert.That(insecure.Catalog.Styles, Is.Empty);
            Assert.That(insecure.Problem, Does.Contain("https"));
            Assert.That(unreadable.Catalog.Styles, Is.Empty);
            Assert.That(unreadable.Problem, Is.Not.Null);
            Assert.That(absent.Problem, Does.Contain("Start the portal"));
        }
    }

    [TestCase(null, "2.0.0")]
    [TestCase("1.0.0", "1.0.0")]
    [TestCase("3.0.0-beta", "3.0.0-beta")]
    public async Task The_latest_listed_stable_version_is_downloaded_unless_one_is_named(string? asked, string expected)
    {
        const string index = "https://api.nuget.org/v3/registration5-gz-semver2/acme.hex/index.json";
        const string page = "https://api.nuget.org/v3/registration5-gz-semver2/acme.hex/page/1.json";
        using HttpClient http = new(new Answers(address => address switch
        {
            index => $$$"""{"items":[{"@id":"{{{page}}}"},{"@id":"x","items":[{"catalogEntry":{"id":"Acme.Hex","version":"2.1.0","listed":false}},{"catalogEntry":{"id":"Acme.Hex","version":"3.0.0-beta","listed":true}}]}]}""",
            page => """{"items":[{"catalogEntry":{"id":"Acme.Hex","version":"1.0.0"}},{"catalogEntry":{"id":"Acme.Hex","version":"2.0.0+build","listed":true}}]}""",
            _ => address == $"https://api.nuget.org/v3-flatcontainer/acme.hex/{expected}/acme.hex.{expected}.nupkg" ? "package" : null,
        }));

        DownloadedPackage package = await new NuGetGallery(http).DownloadAsync(new NuGetPackageReference("ACME.hex", asked), CancellationToken.None);

        Assert.That((package.Id, package.Version, package.Content.Length), Is.EqualTo(("Acme.Hex", expected, 7)));
    }

    [Test]
    public void A_missing_package_is_said_to_be_missing()
    {
        using HttpClient http = new(new Answers(_ => null));

        Assert.That(
            async () => await new NuGetGallery(http).DownloadAsync(new NuGetPackageReference("Acme", null), CancellationToken.None),
            Throws.TypeOf<PackageUnavailableException>().With.Message.Contains("no package named Acme"));
    }

    /// <summary>
    /// Registers each pinned template again from its real package. The entry must come out exactly as it is in
    /// sample-styles.json, so an option that is misspelled or missing there fails here. Needs nuget.org.
    /// </summary>
    [TestCaseSource(typeof(SampleStyles), nameof(SampleStyles.Styles))]
    [Category("EndToEnd")]
    public async Task Registering_a_pinned_template_again_changes_nothing(Style pinned)
    {
        StyleCatalog catalog = Catalog.With(pinned);
        using SocketsHttpHandler handler = new() { AutomaticDecompression = DecompressionMethods.All };
        using HttpClient http = new(handler);

        DownloadedPackage package = await new NuGetGallery(http).DownloadAsync(new NuGetPackageReference(pinned.PackageId, pinned.Version), CancellationToken.None);
        TemplateInspection inspection = new TemplateInspector("Vercuski/SoftwareFactory").Inspect(package.Id, package.Version, package.Content);
        Style style = StyleRegistration.Create(inspection, pinned.Name, pinned.Description, null, catalog);

        using (Assert.EnterMultipleScope())
        {
            // The factory's own templates have everything; another one may have recommendations.
            FindingLevel[] allowed = Catalog.Find(pinned.Key) is null ? [FindingLevel.Pass, FindingLevel.Recommended, FindingLevel.NotChecked] : [FindingLevel.Pass];
            Assert.That(inspection.Findings.Where(finding => !allowed.Contains(finding.Level)), Is.Empty);
            Assert.That(StyleCatalog.StyleJson(style), Is.EqualTo(StyleCatalog.StyleJson(pinned)));
            Assert.That(catalog.With(style).ToJson(), Is.EqualTo(catalog.ToJson()));
            if (Catalog.Find(pinned.Key) is not null)
            {
                Style first = StyleRegistration.Create(inspection, pinned.Name, pinned.Description, null, new StyleCatalog([]));
                Assert.That(first.Key, Is.EqualTo(pinned.Key), "The first registration, without a key, gets the key existing services record.");
                Assert.That(first.Options, Is.EquivalentTo(pinned.Options));
            }
        }
    }

    private sealed class Answers(Func<string, string?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request.RequestUri!.AbsoluteUri) is { } body
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
