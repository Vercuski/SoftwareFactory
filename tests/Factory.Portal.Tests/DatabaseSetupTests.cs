using System.Net;
using System.Text.RegularExpressions;
using Factory.Portal.Database;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Factory.Portal.Tests;

// The first start: the portal asks for a connection string, gives the SQL, and opens once the database is there.
[TestFixture]
internal sealed class DatabaseSetupTests
{
    private const string Entered = "Server=sql.test;Database=Fac]tory's;User ID=portal;Password=s3cret-pw";

    private string folder = null!;
    private FakeDatabase database = null!;
    private FakeGitHub github = null!;

    [SetUp]
    public void SetUp()
    {
        folder = Directory.CreateTempSubdirectory("portal-setup-").FullName;
        database = FakeDatabase.WithSamples();
        database.Problem = "The database is not there.";
        github = PortalPagesTests.Acme();
    }

    [TearDown]
    public void TearDown()
    {
        github.Dispose();
        Directory.Delete(folder, recursive: true);
    }

    private WebApplicationFactory<Program> Portal(string connectionString = "") =>
        PortalPagesTests.Portal(github, ("Portal:Database:ConnectionString", connectionString), ("Portal:Database:Folder", folder))
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddSingleton<IConfigurationDatabase>(database)));

    private static async Task<string> PostAsync(HttpClient client, string path, params (string Name, string Value)[] fields)
    {
        string page = await client.GetStringAsync(new Uri("/setup?change=true", UriKind.Relative));
        string token = Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        using FormUrlEncodedContent form = new(fields.Append(("__RequestVerificationToken", token)).Select(field => KeyValuePair.Create(field.Item1, field.Item2)));
        using HttpResponseMessage response = await client.PostAsync(new Uri(path, UriKind.Relative), form);
        response.EnsureSuccessStatusCode();
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
    }

    [TestCase("/")]
    [TestCase("/create")]
    [TestCase("/templates/register")]
    [TestCase("/services/orders")]
    public async Task On_the_first_start_every_page_leads_to_the_setup_page(string path)
    {
        using WebApplicationFactory<Program> portal = Portal();
        using HttpClient client = portal.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(new Uri(path, UriKind.Relative));
        using HttpResponseMessage health = await client.GetAsync(new Uri("/health", UriKind.Relative));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.RequestMessage!.RequestUri!.AbsolutePath, Is.EqualTo("/setup"));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("SQL Server connection string"));
            Assert.That(health.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }
    }

    [Test]
    public async Task The_connection_string_gives_the_scripts_and_the_portal_opens_once_they_have_run()
    {
        using (WebApplicationFactory<Program> portal = Portal())
        using (HttpClient client = portal.CreateClient())
        {
            string scripts = await PostAsync(client, "/setup/connect", ("connection", Entered));
            string file = await client.GetStringAsync(new Uri("/setup/2-create-schema.sql", UriKind.Relative));
            string tooEarly = await PostAsync(client, "/setup/check");
            database.Problem = null;
            string done = await PostAsync(client, "/setup/check");

            using (Assert.EnterMultipleScope())
            {
                Assert.That(scripts, Does.Contain("CREATE DATABASE [Fac]]tory's];").And.Contain("DB_ID(N'Fac]tory''s')").And.Contain("CREATE TABLE factory.TemplateSetting"));
                Assert.That(scripts, Does.Not.Contain("s3cret-pw").And.Not.Contain("The database is not there."));
                Assert.That(file, Does.Contain("USE [Fac]]tory's];").And.Contain("CREATE TABLE factory.Service").And.Not.Contain("s3cret-pw"));
                Assert.That(tooEarly, Does.Contain("The database is not there.").And.Contain("I have run both"));
                Assert.That(done, Does.Contain("The factory uses").And.Not.Contain("I have run both"));
                Assert.That(await client.GetStringAsync(new Uri("/", UriKind.Relative)), Does.Contain("Acme.Orders"));
            }
        }

        // A new container with the same volume, while SQL Server is down.
        database.Problem = "SQL Server is down.";
        using WebApplicationFactory<Program> restarted = Portal();
        using HttpClient again = restarted.CreateClient();
        Assert.That(await again.GetStringAsync(new Uri("/", UriKind.Relative)), Does.Contain("Acme.Orders"));
        Assert.That(await File.ReadAllTextAsync(Path.Combine(folder, "database.json")), Does.Not.Contain("s3cret-pw").And.Not.Contain("sql.test"));
    }

    [TestCase("", "Enter a connection string")]
    [TestCase("hunter2;nonsense", "not a SQL Server connection string")]
    [TestCase("Database=Factory", "names no server")]
    [TestCase("Server=sql.test", "names no database")]
    [TestCase("Server=sql.test;Database=Master", "SQL Server's own databases")]
    public async Task A_connection_string_that_cannot_work_is_refused(string entered, string reason)
    {
        using WebApplicationFactory<Program> portal = Portal();
        using HttpClient client = portal.CreateClient();

        string page = await PostAsync(client, "/setup/connect", ("connection", entered));

        Assert.That(page, Does.Contain(reason).And.Not.Contain("hunter2"));
        Assert.That(File.Exists(Path.Combine(folder, "database.json")), Is.False);
        Assert.That(database.Checks, Is.Zero);
    }

    [Test]
    public async Task A_connection_string_in_the_settings_is_checked_and_cannot_be_changed_on_the_page()
    {
        using WebApplicationFactory<Program> portal = Portal(FakeDatabase.ConnectionString);
        using HttpClient client = portal.CreateClient();

        string waiting = await client.GetStringAsync(new Uri("/", UriKind.Relative));
        await client.GetStringAsync(new Uri("/create", UriKind.Relative));
        int checks = database.Checks;
        database.Problem = null;
        string ready = await PostAsync(client, "/setup/check");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(waiting, Does.Contain("The database is not there.").And.Not.Contain("Use another connection string"));
            Assert.That(checks, Is.EqualTo(1), "A server that is down is not asked again on every page.");
            Assert.That(ready, Does.Contain("The factory uses"));
            Assert.That(Directory.GetFiles(folder), Is.Empty);
        }
    }

    [Test]
    public void The_warnings_name_what_does_not_work_from_a_container()
    {
        Assert.That(DatabaseConnection.TryParse("Server=tcp:localhost,1433;Database=Factory;User ID=a;Password=b", out DatabaseConnection? local, out _), Is.True);
        Assert.That(DatabaseConnection.TryParse("Server=sql.test;Database=Factory;User ID=a;Password=b", out DatabaseConnection? remote, out _), Is.True);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(local!.Warnings(inContainer: true), Has.One.Contains("host.docker.internal"));
            Assert.That(local.Warnings(inContainer: false), Is.Empty);
            Assert.That(remote!.Warnings(inContainer: true), Is.Empty);
        }
    }
}
