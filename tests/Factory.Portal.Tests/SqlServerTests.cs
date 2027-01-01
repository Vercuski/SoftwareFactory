using System.Text.RegularExpressions;
using Factory.Core;
using Factory.Portal.Database;
using Factory.Tests;
using Microsoft.Data.SqlClient;

namespace Factory.Portal.Tests;

// The scripts and queries against a real SQL Server, whose administrator's connection string is in FACTORY_TEST_SQLSERVER
// (CI starts one). For example: Server=localhost;User ID=sa;Password=...;TrustServerCertificate=True
[TestFixture]
[Category("SqlServer")]
internal sealed partial class SqlServerTests
{
    private const string Login = "factory]test's";
    private const string Password = "P0rtal;test=1";

    private readonly string name = $"Factory's ]Tests {Guid.NewGuid():N}";
    private readonly SqlConfigurationDatabase database = new();
    private string admin = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        admin = Environment.GetEnvironmentVariable("FACTORY_TEST_SQLSERVER") ?? string.Empty;
        if (admin.Length == 0)
        {
            Assert.Ignore("Set FACTORY_TEST_SQLSERVER to an administrator's connection string to run these tests.");
        }

        await CreateLoginAsync();
    }

    private Task CreateLoginAsync() =>
        RunAsync($"IF SUSER_ID(N'factory]test''s') IS NULL CREATE LOGIN [factory]]test's] WITH PASSWORD = N'{Password}', CHECK_POLICY = OFF;");

    [OneTimeTearDown]
    public async Task TearDown()
    {
        if (admin.Length > 0)
        {
            SqlConnection.ClearAllPools();
            string quoted = $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]";
            await RunAsync($"IF DB_ID(N'{name.Replace("'", "''", StringComparison.Ordinal)}') IS NOT NULL BEGIN ALTER DATABASE {quoted} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {quoted}; END");
            await RunAsync("DROP LOGIN [factory]]test's];");
        }
    }

    // As SSMS and sqlcmd do: GO ends a batch, and every batch runs on one connection.
    private async Task RunAsync(string script)
    {
        await using SqlConnection sql = new(new SqlConnectionStringBuilder(admin) { InitialCatalog = "master", Pooling = false }.ConnectionString);
        await sql.OpenAsync();
        foreach (string batch in Go().Split(script).Where(batch => !string.IsNullOrWhiteSpace(batch)))
        {
            await using SqlCommand command = new(batch, sql);
            await command.ExecuteNonQueryAsync();
        }
    }

    private DatabaseConnection Connection(string password = Password)
    {
        SqlConnectionStringBuilder builder = new(admin) { InitialCatalog = name, UserID = Login, Password = password, ConnectTimeout = 10 };
        Assert.That(DatabaseConnection.TryParse(builder.ConnectionString, out DatabaseConnection? connection, out string? problem), Is.True, problem);
        return connection!;
    }

    [Test]
    public async Task The_scripts_create_a_database_that_the_portals_login_can_use()
    {
        DatabaseConnection connection = Connection();
        Style vsca = SampleStyles.Catalog.Find("vsca")!;
        Style quoted = vsca with { Key = "quoted", Name = "It's [quoted]", Options = [] };
        StoredSetting[] shared = [new("B:Second", null, true, true), new("A:First", "värde ' ; --", false, false)];
        StoredSetting[] own = [new("B:Second", "cipher", true, false)];

        // Without its login: the scripts still run, and the next check is not answered with the old error.
        await RunAsync("DROP LOGIN [factory]]test's];");
        DatabaseCheck noLogin = await database.CheckAsync(connection, CancellationToken.None);
        await CreateLoginAsync();
        DatabaseCheck nothing = await database.CheckAsync(connection, CancellationToken.None);
        await RunAsync(DatabaseScripts.CreateDatabase(connection));
        await RunAsync(DatabaseScripts.CreateSchema(connection));
        DatabaseCheck ready = await database.CheckAsync(connection, CancellationToken.None);

        IReadOnlyList<Style> atFirst = await database.ReadStylesAsync(connection, CancellationToken.None);
        await database.SaveTemplateAsync(connection, vsca with { Name = "Before" }, [], null, CancellationToken.None);
        await database.SaveTemplateAsync(connection, vsca, shared, "octocat", CancellationToken.None);
        await database.SaveTemplateAsync(connection, quoted, [shared[1]], null, CancellationToken.None);
        await database.SaveServiceAsync(connection, "acme/orders", "vsca", shared[1..], null, CancellationToken.None);
        await database.SaveServiceAsync(connection, "Acme/Orders", "no-such-template", own, null, CancellationToken.None);

        // A second run changes nothing.
        await RunAsync(DatabaseScripts.CreateDatabase(connection));
        await RunAsync(DatabaseScripts.CreateSchema(connection));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(noLogin.Problem, Does.Contain("refused the login"));
            Assert.That(nothing.Problem, Does.Contain("Run the first script"));
            Assert.That(ready, Is.EqualTo(new DatabaseCheck(true)));
            Assert.That(await database.ReadTemplateAsync(connection, "VSCA", CancellationToken.None), Is.EqualTo(shared));
            Assert.That(await database.ReadServiceAsync(connection, "acme/orders", CancellationToken.None), Is.EqualTo(own));
            Assert.That(atFirst, Is.Empty, "A new factory has no template.");
            Assert.That(
                (await database.ReadStylesAsync(connection, CancellationToken.None)).Select(StyleCatalog.StyleJson),
                Is.EqualTo(new[] { StyleCatalog.StyleJson(vsca), StyleCatalog.StyleJson(quoted) }));
            Assert.That(async () => await database.SaveTemplateAsync(connection, vsca, [shared[1], shared[1]], null, CancellationToken.None), Throws.TypeOf<DatabaseUnavailableException>());
            Assert.That(await database.ReadTemplateAsync(connection, "vsca", CancellationToken.None), Is.EqualTo(shared), "A failed save changes nothing.");

            await database.RemoveTemplateAsync(connection, "vsca", CancellationToken.None);
            Assert.That((await database.ReadStylesAsync(connection, CancellationToken.None)).Select(style => style.Key), Is.EqualTo(new[] { "quoted" }));
            Assert.That(await database.ReadServiceAsync(connection, "acme/orders", CancellationToken.None), Is.EqualTo(own), "A service outlives its template.");
        }
    }

    [Test]
    public async Task A_wrong_password_is_named_as_the_cause()
    {
        DatabaseCheck check = await database.CheckAsync(Connection("wrong"), CancellationToken.None);

        Assert.That(check.Problem, Does.Contain("refused the login").And.Not.Contain("wrong"));
    }

    [GeneratedRegex(@"^GO\s*$", RegexOptions.Multiline)]
    private static partial Regex Go();
}
