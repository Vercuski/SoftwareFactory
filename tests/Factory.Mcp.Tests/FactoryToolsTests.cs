using Factory.Core;
using Factory.Mcp;
using Factory.Tests;
using ModelContextProtocol;

namespace Factory.Mcp.Tests;

/// <summary>The tools' own logic. Everything here is refused before `dotnet new` would run.</summary>
[TestFixture]
internal sealed class FactoryToolsTests
{
    private static readonly StyleCatalog Catalog = SampleStyles.Catalog;
    private string _root = null!;
    private FactoryTools _tools = null!;

    [SetUp]
    public void CreateWorkspace()
    {
        _root = Path.Combine(Path.GetTempPath(), "factory-mcp-tools-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _tools = new FactoryTools(new Workspace(_root), Catalog, new RuleCatalog());
    }

    [TearDown]
    public void DeleteWorkspace() => Directory.Delete(_root, recursive: true);

    [Test]
    public void With_nothing_registered_the_tools_say_so()
    {
        FactoryTools tools = new(new Workspace(_root), new StyleCatalog([]), new RuleCatalog());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(tools.ListStyles().Styles, Is.Empty);
            Assert.That(tools.ListStyles().Note, Does.Contain("No template is registered yet"));
            Assert.That(_tools.ListStyles().Note, Is.Null);
            Assert.That(() => tools.NewService("vsca", "Orders"), Throws.TypeOf<McpException>().With.Message.Contains("No template is registered yet"));
        }
    }

    [Test]
    public void List_styles_returns_every_style_with_its_pinned_template() =>
        Assert.That(
            _tools.ListStyles().Styles.Select(style => (style.Key, style.Template)),
            Is.EqualTo(Catalog.Styles.Select(style => (style.Key, $"{style.PackageId}@{style.Version}"))));

    [TestCase("vsca")]
    [TestCase("ONION")]
    [TestCase("eda")]
    [TestCase("microservice")]
    public void Describe_style_lists_the_options_and_their_values(string key)
    {
        StyleDetails details = _tools.DescribeStyle(key);
        Style style = Catalog.Find(key)!;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(details.Options.Select(option => option.Name), Is.EqualTo(style.Options.Select(option => option.Name)));
            Assert.That(details.Options.Single(option => option.Name == "--ci").Values, Is.EqualTo(new[] { "none", "github" }));
            Assert.That(details.Options.Single(option => option.Name == "--agents").Values, Is.EqualTo(new[] { "none", "generic", "claude" }));
            Assert.That(details.Options.Single(option => option.Name == "--codeql"), Has.Property("Values").EqualTo(new[] { "true", "false" }).And.Property("Default").EqualTo("true"));
        }
    }

    [Test]
    public void Describe_style_names_the_styles_for_an_unknown_key() =>
        Assert.That(() => _tools.DescribeStyle("hexagonal"), Throws.TypeOf<McpException>().With.Message.Contains("vsca"));

    [TestCase("My Service")]
    [TestCase("1Orders")]
    [TestCase("Orders.")]
    [TestCase("../Orders")]
    public Task New_service_refuses_an_invalid_name(string name) =>
        Assert.ThatAsync(
            () => _tools.NewService("vsca", name), Throws.TypeOf<McpException>().With.Message.Contains("not a valid service name"));

    [Test]
    public Task New_service_refuses_an_unknown_style() =>
        Assert.ThatAsync(
            () => _tools.NewService("hexagonal", "Orders"), Throws.TypeOf<McpException>().With.Message.Contains("Unknown style"));

    [Test]
    public Task New_service_refuses_an_option_the_style_does_not_have() =>
        Assert.ThatAsync(
            () => _tools.NewService("vsca", "Orders", options: new() { ["--web"] = "true" }),
            Throws.TypeOf<McpException>().With.Message.Contains("not an option of the 'vsca' style"));

    [Test]
    public Task New_service_refuses_a_value_the_option_does_not_allow() =>
        Assert.ThatAsync(
            () => _tools.NewService("vsca", "Orders", options: new() { ["--database"] = "Oracle" }),
            Throws.TypeOf<McpException>().With.Message.Contains("PostgreSql"));

    [TestCase("../outside")]
    [TestCase("..")]
    public Task New_service_refuses_an_output_outside_the_workspace(string output) =>
        Assert.ThatAsync(
            () => _tools.NewService("vsca", "Orders", output), Throws.TypeOf<McpException>().With.Message.Contains("outside the workspace"));

    [Test]
    public async Task New_service_refuses_a_folder_with_files_in_it()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Orders"));
        File.WriteAllText(Path.Combine(_root, "Orders", "keep.txt"), "mine");

        await Assert.ThatAsync(() => _tools.NewService("vsca", "Orders"), Throws.TypeOf<McpException>().With.Message.Contains("already has files"));
        Assert.That(File.ReadAllText(Path.Combine(_root, "Orders", "keep.txt")), Is.EqualTo("mine"));
    }

    [Test]
    public Task Verify_service_refuses_a_path_outside_the_workspace() =>
        Assert.ThatAsync(
            () => _tools.VerifyService(".."), Throws.TypeOf<McpException>().With.Message.Contains("outside the workspace"));

    [Test]
    public Task Verify_service_refuses_a_missing_path() =>
        Assert.ThatAsync(
            () => _tools.VerifyService("missing"), Throws.TypeOf<McpException>().With.Message.Contains("does not exist"));

    [Test]
    public Task Verify_service_refuses_a_folder_without_a_solution_or_project() =>
        Assert.ThatAsync(
            () => _tools.VerifyService("."), Throws.TypeOf<McpException>().With.Message.Contains("no solution or project"));
}
