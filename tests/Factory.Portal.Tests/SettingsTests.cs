using System.Net;
using System.Text.RegularExpressions;
using Factory.Cli.Tests;
using Factory.Core.Registration;
using Factory.Portal.Database;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Factory.Portal.Tests;

// The values that a template's services share, and a service's own, through the real pages and a database in memory.
[TestFixture]
internal sealed class SettingsTests
{
    private const string AppSettingsJson = """
        {
          "ConnectionStrings": {
            // Comments are allowed here.
            "Database": "Server=localhost;User ID=sa;Password=<password>"
          },
          "Messaging": { "Provider": "RabbitMQ", "AutoProvision": true, "ServiceName": "Hexagonal", "RetryDelays": [ "1", "5" ] },
          "Logging": { "LogLevel": { "Default": "Information" } },
          "AllowedHosts": "*"
        }
        """;

    private FakeDatabase database = null!;
    private FakeGitHub github = null!;
    private FakeGitHub gallery = null!;
    private WebApplicationFactory<Program> portal = null!;
    private HttpClient client = null!;

    [SetUp]
    public void SetUp()
    {
        database = FakeDatabase.WithSamples();
        github = PortalPagesTests.Acme();
        gallery = TemplateRegistrationTests.Gallery(TemplatePackage.Pack(
            ("content/Hexagonal.Api/appsettings.json", AppSettingsJson), ("content/Hexagonal.AppHost/appsettings.json", "{ \"OnlyLocal\": 1 }")));
        portal = PortalPagesTests.Portal(github).WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<IConfigurationDatabase>(database);
            services.AddHttpClient<NuGetGallery>().ConfigurePrimaryHttpMessageHandler(() => gallery);
        }));
        client = portal.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        client.Dispose();
        portal.Dispose();
        gallery.Dispose();
        github.Dispose();
    }

    private async Task<(string Page, string Address)> PostAsync(string from, string path, params (string Name, string Value)[] fields)
    {
        string page = await client.GetStringAsync(new Uri(from, UriKind.Relative));
        string token = Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        using FormUrlEncodedContent form = new(fields.Append(("__RequestVerificationToken", token)).Select(field => KeyValuePair.Create(field.Item1, field.Item2)));
        using HttpResponseMessage response = await client.PostAsync(new Uri(path, UriKind.Relative), form);
        response.EnsureSuccessStatusCode();
        return (WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()), response.RequestMessage!.RequestUri!.AbsolutePath);
    }

    private static (string Name, string Value)[] Lines(params (string Name, string Value, bool Secret)[] lines) =>
        [("settings", $"{lines.Length}"), .. lines.SelectMany((line, index) => new[]
        {
            ($"setting-{index}-name", line.Name), ($"setting-{index}-value", line.Value), ($"setting-{index}-secret", line.Secret ? "true" : string.Empty),
        })];

    private Task<(string Page, string Address)> InspectAsync() => PostAsync(
        "/templates/register", "/templates/inspect", ("name", "Hexagonal"), ("description", "Ports."), ("package", "https://www.nuget.org/packages/Acme.Hexagonal"), ("key", ""));

    private string? Reveal(StoredSetting setting) => portal.Services.GetRequiredService<SettingsStore>().Reveal(setting);

    [Test]
    public async Task The_report_asks_for_what_the_template_reads()
    {
        (string page, _) = await InspectAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(page, Does.Contain("<code>ConnectionStrings:Database</code>").And.Contain("Required").And.Not.Contain("Password=<password>"));
            Assert.That(page, Does.Contain("<code>Messaging:RetryDelays:1</code>").And.Contain("value=\"RabbitMQ\"").And.Contain("<code>Messaging:ServiceName</code>"));
            Assert.That(Regex.Match(page, "setting-3-value\"[^>]*>").Value, Is.Not.Empty.And.Not.Contain("value=\"Hexagonal\""), "Each service has its own name.");
            Assert.That(page, Does.Not.Contain("<code>Logging").And.Not.Contain("<code>AllowedHosts").And.Not.Contain("OnlyLocal"));
        }
    }

    [Test]
    public async Task A_template_keeps_its_secrets_encrypted_hidden_and_until_they_are_removed()
    {
        (_, string report) = await InspectAsync();
        string id = report.Split('/')[^1];
        (string saved, _) = await PostAsync(report, "/templates/save",
            [("report", id), .. Lines(("ConnectionStrings:Database", "Password=hunter2", true), ("Messaging:Provider", "RabbitMQ", false), ("Extra__Key", "x", false), ("", "", false))]);
        IReadOnlyList<StoredSetting> first = database.Templates["hexagonal"];
        await PostAsync(report, "/templates/save", [("report", id), .. Lines(("ConnectionStrings:Database", "", false), ("Messaging:Provider", "", false))]);
        IReadOnlyList<StoredSetting> second = database.Templates["hexagonal"];
        await PostAsync(report, "/templates/save", [("report", id), ("setting-0-clear", "true"), .. Lines(("ConnectionStrings:Database", "", true))]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(saved, Does.Contain("is registered, with its settings").And.Contain("Saved. Leave empty to keep it.").And.Not.Contain("hunter2"));
            Assert.That(first.Select(setting => (setting.Name, setting.IsSecret, setting.IsRequired)), Is.EqualTo(new[]
            {
                ("ConnectionStrings:Database", true, true), ("Messaging:Provider", false, false), ("Extra:Key", false, false),
            }));
            Assert.That(first[0].Value, Does.Not.Contain("hunter2"));
            Assert.That(Reveal(first[0]), Is.EqualTo("Password=hunter2"));
            Assert.That(second[0], Is.EqualTo(first[0] with { IsRequired = true }), "An empty field keeps a secret, even with its box unticked.");
            Assert.That(second[1].Value, Is.Null);
            Assert.That(database.Templates["hexagonal"].Single().Value, Is.Null);
        }
    }

    [TestCase("Bad name!", "x", "cannot be the name of a setting")]
    [TestCase("", "hunter2", "has a value but no name")]
    [TestCase("messaging:provider", "x", "is there twice")]
    public async Task Settings_that_cannot_be_right_are_not_saved(string name, string value, string reason)
    {
        (_, string report) = await InspectAsync();

        (string page, _) = await PostAsync(report, "/templates/save", [("report", report.Split('/')[^1]), .. Lines(("Messaging:Provider", "a", false), (name, value, false))]);

        Assert.That(page, Does.Contain(reason).And.Not.Contain("hunter2"));
        Assert.That(database.Templates, Is.Empty);
    }

    [Test]
    public async Task A_service_uses_the_templates_values_until_it_has_its_own()
    {
        const string page = "/services/orders/settings";
        database.Templates["vsca"] = [new("ConnectionStrings:Database", null, true, true), new("Messaging:Provider", "RabbitMQ", false, false)];
        string before = await client.GetStringAsync(new Uri(page, UriKind.Relative));

        (string after, _) = await PostAsync(page, page, Lines(("ConnectionStrings:Database", "Password=hunter2", true), ("Messaging:Provider", "", false), ("Orders:Limit", "5", false)));
        IReadOnlyList<StoredSetting> own = database.Services["acme/orders"];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Does.Contain("1 required setting has no value").And.Contain("placeholder=\"RabbitMQ\""));
            Assert.That(after, Does.Contain("The settings are saved.").And.Not.Contain("no value, here").And.Not.Contain("hunter2").And.Contain("value=\"Orders:Limit\""));
            Assert.That(own.Select(setting => setting.Name), Is.EqualTo(new[] { "ConnectionStrings:Database", "Orders:Limit" }), "Only the service's own values are kept.");
            Assert.That(Reveal(own[0]), Is.EqualTo("Password=hunter2"));
        }
    }

    [Test]
    public async Task A_database_that_is_down_is_reported_and_the_rest_of_the_portal_works()
    {
        await client.GetStringAsync(new Uri("/", UriKind.Relative));
        database.Problem = "SQL Server is down.";

        string settings = await client.GetStringAsync(new Uri("/services/orders/settings", UriKind.Relative));
        (string report, _) = await InspectAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(settings, Does.Contain("SQL Server is down."));
            Assert.That(report, Does.Contain("SQL Server is down.").And.Contain("The factory can use this template"));
            Assert.That(await client.GetStringAsync(new Uri("/", UriKind.Relative)), Does.Contain("Acme.Orders"));
        }
    }
}
