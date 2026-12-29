using System.Collections.Concurrent;
using System.Text.Json;
using Factory.Core;
using Factory.Mcp;
using Factory.Tests;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Factory.Mcp.Tests;

/// <summary>
/// Starts the server as an agent would, over stdio, and calls every tool: it creates a vsca service with the
/// analyzers on, builds and tests it, then breaks one rule and checks the finding comes back in structured form.
/// Needs nuget.org for the template pack and the service's packages, and takes a few minutes.
/// </summary>
[TestFixture]
[Category("EndToEnd")]
[NonParallelizable]
internal sealed class EndToEndTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(15);
    private readonly ConcurrentQueue<string> _serverErrors = new();
    private string _root = null!;
    private string _catalog = null!;
    private McpClient _client = null!;

    [OneTimeSetUp]
    public async Task StartServer()
    {
        _root = Path.Combine(Path.GetTempPath(), "factory-mcp-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _catalog = _root + ".json";
        await File.WriteAllTextAsync(_catalog, SampleStyles.Catalog.ToJson());

        // The server's own build output sits next to the tests.
        string server = Path.Combine(AppContext.BaseDirectory, "Factory.Mcp.dll");
        StdioClientTransport transport = new(new StdioClientTransportOptions
        {
            Name = "factory",
            Command = "dotnet",
            Arguments = [server, "--workspace", _root],
            EnvironmentVariables = new Dictionary<string, string?>
            {
                // A template folder of its own, kept between runs so the pack is downloaded once.
                ["FACTORY_HOME"] = Path.Combine(Path.GetTempPath(), "factory-mcp-e2e-home"),

                // The tests' own catalog, not the one on the main branch.
                [LiveStyleCatalog.Variable] = _catalog,
            },
            StandardErrorLines = _serverErrors.Enqueue,
        });
        using CancellationTokenSource timeout = new(TimeSpan.FromMinutes(1));
        _client = await McpClient.CreateAsync(transport, cancellationToken: timeout.Token);
    }

    [OneTimeTearDown]
    public async Task StopServer()
    {
        await _client.DisposeAsync();
        File.Delete(_catalog);
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A build server can hold a file for a moment; the temp folder is cleaned up later either way.
        }
    }

    [Test]
    public void The_server_reports_its_package_version()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_client.ServerInfo!.Name, Is.EqualTo("factory"));
            Assert.That(_client.ServerInfo.Version, Is.EqualTo(ServerVersion.Current));
            Assert.That(_client.ServerInfo.Version, Does.Not.Match(@"^\d+\.0\.0\.0$"));
        }
    }

    [Test]
    public async Task The_server_offers_the_five_tools_with_their_annotations()
    {
        IList<McpClientTool> tools = await _client.ListToolsAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tools.Select(tool => tool.Name).Order(StringComparer.Ordinal),
                Is.EqualTo(new[] { "describe_style", "explain_rule", "list_styles", "new_service", "verify_service" }));
            Assert.That(tools.Select(tool => tool.Description), Has.All.Length.GreaterThan(80));
            Assert.That(tools.Where(tool => tool.ProtocolTool.Annotations?.ReadOnlyHint == true).Select(tool => tool.Name).Order(StringComparer.Ordinal),
                Is.EqualTo(new[] { "describe_style", "explain_rule", "list_styles" }));
            Assert.That(tools.Select(tool => tool.ProtocolTool.OutputSchema), Has.All.Not.Null);
        }
    }

    [Test]
    public async Task List_describe_and_explain_answer_with_structured_content()
    {
        JsonElement styles = await CallAsync("list_styles", []);
        JsonElement vsca = await CallAsync("describe_style", new() { ["style"] = "vsca" });
        JsonElement rule = await CallAsync("explain_rule", new() { ["id"] = "VBB1004" });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(styles.GetProperty("styles").EnumerateArray().Select(s => s.GetProperty("key").GetString()), Is.EqualTo(SampleStyles.Catalog.Styles.Select(style => style.Key)).And.SupersetOf(new[] { "vsca", "onion", "eda" }));
            Assert.That(vsca.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("name").GetString()), Does.Contain("--source-generators"));
            Assert.That(rule.GetProperty("rule").GetProperty("title").GetString(), Is.EqualTo("Type must be sealed"));
            Assert.That(rule.GetProperty("configurationKey").GetString(), Is.EqualTo("vbb_sealed_types"));
        }
    }

    [Test]
    public async Task A_path_outside_the_workspace_is_an_error_result()
    {
        CallToolResult result = await _client.CallToolAsync("verify_service", new Dictionary<string, object?> { ["path"] = "../.." });

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.IsError, Is.True);
            Assert.That(Text(result), Does.Contain("outside the workspace"));
        }
    }

    [Test]
    public async Task New_service_then_verify_service_builds_tests_and_reports_findings()
    {
        JsonElement created = await CallAsync("new_service", new()
        {
            ["style"] = "vsca",
            ["name"] = "Shop.Orders",
            ["options"] = new Dictionary<string, string> { ["--source-generators"] = "true" },
        });
        string path = created.GetProperty("path").GetString()!;
        Assert.That(path, Is.EqualTo("Shop.Orders"), Text(created));
        Assert.That(File.Exists(Path.Combine(_root, path, "Shop.Orders.slnx")), Is.True);

        JsonElement clean = await CallAsync("verify_service", new() { ["path"] = path });
        Assert.That(clean.GetProperty("buildSucceeded").GetBoolean(), Is.True, Text(clean));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(clean.GetProperty("architectureFindings").GetArrayLength(), Is.Zero, Text(clean));
            Assert.That(clean.GetProperty("tests").GetProperty("succeeded").GetBoolean(), Is.True, Text(clean));
            Assert.That(clean.GetProperty("tests").GetProperty("passed").GetInt32(), Is.GreaterThan(50), Text(clean));
        }

        // Break VBB1004: a slice handler that is not sealed.
        string slice = Path.Combine(_root, path, "Shop.Orders.Presentation.API", "Features", "Sample", "GetSample.cs");
        string source = await File.ReadAllTextAsync(slice);
        Assert.That(source, Does.Contain("public sealed class Handler("));
        await File.WriteAllTextAsync(slice, source.Replace("public sealed class Handler(", "public class Handler(", StringComparison.Ordinal));

        JsonElement broken = await CallAsync("verify_service", new() { ["path"] = path, ["runTests"] = false });
        JsonElement finding = broken.GetProperty("architectureFindings").EnumerateArray().FirstOrDefault();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(broken.GetProperty("buildSucceeded").GetBoolean(), Is.False, Text(broken));
            Assert.That(finding.ValueKind, Is.EqualTo(JsonValueKind.Object), Text(broken));
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(finding.GetProperty("id").GetString(), Is.EqualTo("VBB1004"));
            Assert.That(finding.GetProperty("file").GetString(), Is.EqualTo("Shop.Orders.Presentation.API/Features/Sample/GetSample.cs"));
            Assert.That(finding.GetProperty("line").GetInt32(), Is.GreaterThan(0));
            Assert.That(broken.GetProperty("tests").GetProperty("ran").GetBoolean(), Is.False);
        }
    }

    private async Task<JsonElement> CallAsync(string tool, Dictionary<string, object?> arguments)
    {
        using CancellationTokenSource timeout = new(Timeout);
        CallToolResult result = await _client.CallToolAsync(tool, arguments, cancellationToken: timeout.Token);
        Assert.That(result.IsError, Is.Not.True, () => $"{tool}: {Text(result)}\nServer: {string.Join("\n", _serverErrors.TakeLast(20))}");
        Assert.That(result.StructuredContent, Is.Not.Null, tool);
        return result.StructuredContent!.Value;
    }

    private static string Text(CallToolResult result) =>
        string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));

    private static string Text(JsonElement element) => element.GetRawText();
}
