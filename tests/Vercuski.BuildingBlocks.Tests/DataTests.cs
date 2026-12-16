using System.Data;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vercuski.BuildingBlocks.Data;
using Vercuski.BuildingBlocks.Data.MySql;
using Vercuski.BuildingBlocks.Data.PostgreSql;
using Vercuski.BuildingBlocks.Data.SqlServer;

namespace Vercuski.BuildingBlocks.Tests;

internal sealed class DataTests
{
    private const string Reachable = "Data Source=:memory:";
    private const string Unreachable = "Data Source=/no/such/directory/health.db;Mode=ReadOnly";

    // SQLite throws ArgumentException when the connection is created, as for a malformed string.
    private const string Rejected = "NotAnOption=1";
    private const string Hangs = "hangs";

    [TestCase("mssql", "SqlConnection")]
    [TestCase("POSTGRESQL", "NpgsqlConnection")]
    [TestCase("MySQL", "MySqlConnection")]
    public void Each_provider_package_creates_its_own_unopened_connection(string platform, string connectionType)
    {
        var registry = new DatabaseProviderRegistry().AddSqlServer().AddPostgreSql().AddMySql();

        using var connection = registry.GetProvider(platform).CreateConnection("Server=db;Database=app");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(connection.GetType().Name, Is.EqualTo(connectionType));
            Assert.That(connection.Database, Is.EqualTo("app"));
            Assert.That(connection.State, Is.EqualTo(ConnectionState.Closed));
        }
    }

    [Test]
    public void Registry_rejects_a_second_provider_for_a_platform() =>
        Assert.That(
            () => new DatabaseProviderRegistry().AddMySql().AddMySql(),
            Throws.InvalidOperationException.With.Message.Contains("MySQL"));

    [Test]
    public void Registry_names_the_registered_platforms_when_one_is_missing() =>
        Assert.That(
            () => new DatabaseProviderRegistry().AddMySql().AddSqlServer().GetProvider("Oracle"),
            Throws.TypeOf<NotSupportedException>().With.Message.Contains("MySQL, MSSQL"));

    [Test]
    public void Each_side_uses_its_own_engine_and_connection_string()
    {
        using var services = Services("Server=db;Database=reads", "Server=db;Database=writes", new PostgreSqlDatabaseProvider(), new SqlServerDatabaseProvider());

        using var read = services.GetRequiredService<IDbReadOnlyConnectionFactory>().CreateConnection();
        using var write = services.GetRequiredService<IDbWriteConnectionFactory>().CreateConnection();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(read.GetType().Name, Is.EqualTo("NpgsqlConnection"));
            Assert.That(read.Database, Is.EqualTo("reads"));
            Assert.That(write.GetType().Name, Is.EqualTo("SqlConnection"));
            Assert.That(write.Database, Is.EqualTo("writes"));
        }
    }

    [Test]
    public void A_missing_connection_string_stops_the_host()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection([new("ConnectionStrings:QueryDbConnection", Reachable)]);
        builder.Services.AddReadWriteDatabase(builder.Configuration, new SqliteProvider());
        using var host = builder.Build();

        Assert.That(
            async () => await host.StartAsync(),
            Throws.TypeOf<OptionsValidationException>().With.Message.Contains(nameof(ConnectionStringOptions.CommandDbConnection)));
    }

    [TestCase(Reachable, Reachable, HealthStatus.Healthy, "Both databases are reachable.")]
    [TestCase(Unreachable, Reachable, HealthStatus.Unhealthy, "The query database is not reachable.")]
    [TestCase(Reachable, Unreachable, HealthStatus.Unhealthy, "The command database is not reachable.")]
    [TestCase(Unreachable, Unreachable, HealthStatus.Unhealthy, "Neither database is reachable.")]
    [TestCase(Rejected, Reachable, HealthStatus.Unhealthy, "The query database is not reachable.")]
    public async Task Health_check_reports_each_side(string query, string command, HealthStatus status, string description)
    {
        var entry = await CheckAsync(query, command);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.Status, Is.EqualTo(status));
            Assert.That(entry.Description, Is.EqualTo(description));
            Assert.That(entry.Exception, Is.Null);
            Assert.That(entry.Data["queryDatabase"], Is.EqualTo(query == Reachable ? "Reachable" : "Unreachable"));
            Assert.That(entry.Data["commandDatabase"], Is.EqualTo(command == Reachable ? "Reachable" : "Unreachable"));
        }
    }

    [Test]
    public async Task Health_check_stops_waiting_for_a_driver_that_ignores_cancellation()
    {
        // Without its own timeout the check would never finish; WaitAsync fails the test instead.
        var entry = await CheckAsync(Hangs, Reachable, TimeSpan.FromMilliseconds(200)).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.That(entry.Status, Is.EqualTo(HealthStatus.Unhealthy));
    }

    private static async Task<HealthReportEntry> CheckAsync(string query, string command, TimeSpan? timeout = null)
    {
        await using var services = Services(query, command, new SqliteProvider(), null, timeout);
        var report = await services.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        return report.Entries["Database"];
    }

    private static ServiceProvider Services(
        string query, string command, IDatabaseProvider queryProvider, IDatabaseProvider? commandProvider, TimeSpan? timeout = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
            [
                new("ConnectionStrings:QueryDbConnection", query),
                new("ConnectionStrings:CommandDbConnection", command),
            ])
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddReadWriteDatabase(configuration, queryProvider, commandProvider);
        services.AddHealthChecks().AddReadWriteDatabase(timeout: timeout);
        return services.BuildServiceProvider();
    }

    private sealed class SqliteProvider : IDatabaseProvider
    {
        public string Platform => "SQLite";

        public DbConnection CreateConnection(string connectionString) =>
            connectionString == Hangs ? new HangingConnection() : new SqliteConnection(connectionString);
    }

    private sealed class HangingConnection : SqliteConnection
    {
        public override Task OpenAsync(CancellationToken cancellationToken) => Task.Delay(Timeout.Infinite, CancellationToken.None);
    }
}
