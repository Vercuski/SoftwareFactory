using Factory.Core;
using Factory.Tests;
using NUnit.Framework;

namespace Factory.Cli.Tests;

[TestFixture]
internal sealed class CommandLineTests
{
    private static readonly StyleCatalog Catalog = SampleStyles.Catalog;

    private static Command Parse(params string[] args) => CommandLine.Parse(args, Catalog);

    private static NewCommand ParseNew(params string[] args)
    {
        Command command = Parse(args);
        Assert.That(command, Is.TypeOf<NewCommand>());
        return (NewCommand)command;
    }

    [TestCase]
    [TestCase("help")]
    [TestCase("--help")]
    [TestCase("-h")]
    [TestCase("new", "--help")]
    [TestCase("new", "Demo", "-h")]
    [TestCase("styles", "--help")]
    public void Help_is_recognized(params string[] args) =>
        Assert.That(Parse(args), Is.TypeOf<HelpCommand>());

    [Test]
    public void Styles_is_recognized() => Assert.That(Parse("styles"), Is.TypeOf<StylesCommand>());

    [TestCase("vsca", "vsca")]
    [TestCase("onion", "onionarch")]
    [TestCase("ONION", "onionarch")]
    [TestCase("eda", "eda")]
    [TestCase("microservice", "microservice")]
    public void New_selects_the_template_for_the_style(string style, string shortName)
    {
        NewCommand command = ParseNew("new", "Demo", "--style", style);

        Assert.That(command.Name, Is.EqualTo("Demo"));
        Assert.That(command.Style.ShortName, Is.EqualTo(shortName));
        Assert.That(command.Output, Is.Null);
        Assert.That(command.ExtraArguments, Is.Empty);
    }

    [TestCase("--style", "vsca", "-o", "out", "Demo")]
    [TestCase("Demo", "-s", "vsca", "--output", "out")]
    [TestCase("Demo", "--style=vsca", "--output=out")]
    public void New_accepts_options_in_any_order_and_form(params string[] args)
    {
        NewCommand command = ParseNew(["new", .. args]);

        Assert.That(command.Name, Is.EqualTo("Demo"));
        Assert.That(command.Style.Key, Is.EqualTo("vsca"));
        Assert.That(command.Output, Is.EqualTo("out"));
    }

    [Test]
    public void New_passes_everything_after_the_separator_through()
    {
        NewCommand command = ParseNew("new", "Demo", "-s", "onion", "--", "--web", "true", "--style", "x", "--", "-h");

        Assert.That(command.Style.Key, Is.EqualTo("onion"));
        Assert.That(command.ExtraArguments, Is.EqualTo(new[] { "--web", "true", "--style", "x", "--", "-h" }));
    }

    [Test]
    public void New_writes_the_catalog_entry_unless_told_not_to()
    {
        Assert.That(ParseNew("new", "Demo", "--style", "vsca").CatalogInfo, Is.True);
        Assert.That(ParseNew("new", "Demo", "--no-catalog", "--style", "vsca").CatalogInfo, Is.False);

        // After the separator it is a `dotnet new` argument like any other.
        NewCommand passedOn = ParseNew("new", "Demo", "--style", "vsca", "--", "--no-catalog");
        Assert.That(passedOn.CatalogInfo, Is.True);
        Assert.That(passedOn.ExtraArguments, Is.EqualTo(new[] { "--no-catalog" }));
    }

    [TestCase("Unknown command", "build")]
    [TestCase("Unexpected argument", "styles", "extra")]
    [TestCase("name is required", "new", "--style", "vsca")]
    [TestCase("'--style' is required", "new", "Demo")]
    [TestCase("Unknown style", "new", "Demo", "--style", "hexagonal")]
    [TestCase("needs a value", "new", "Demo", "--style")]
    [TestCase("needs a value", "new", "Demo", "--style=")]
    [TestCase("needs a value", "new", "Demo", "--style", "-o", "out")]
    [TestCase("Unexpected argument", "new", "Demo", "Second", "--style", "vsca")]
    [TestCase("Unknown option", "new", "Demo", "--style", "vsca", "--database", "MySql")]
    public void Invalid_input_is_explained(string message, params string[] args)
    {
        Command command = Parse(args);

        Assert.That(command, Is.TypeOf<InvalidCommand>());
        Assert.That(((InvalidCommand)command).Message, Does.Contain(message));
    }

    [TestCase("Acme.Orders", true)]
    [TestCase("_Orders-2", true)]
    [TestCase("2Orders", false)]
    [TestCase("Acme..Orders", false)]
    [TestCase("../Orders", false)]
    [TestCase("My Service", false)]
    [TestCase("", false)]
    public void Service_names_are_validated(string name, bool valid) =>
        Assert.That(Parse("new", name, "--style", "vsca"), valid ? Is.TypeOf<NewCommand>() : Is.TypeOf<InvalidCommand>());

    [Test]
    public void Dotnet_new_arguments_keep_the_extra_options()
    {
        NewCommand command = ParseNew("new", "Demo", "-s", "onion", "-o", "out", "--", "--web", "true");

        Assert.That(
            TemplateRunner.NewArguments(command.Style, command.Name, command.Output, command.ExtraArguments, "hive"),
            Is.EqualTo(new[]
            {
                "new", "onionarch", "--name", "Demo", "--output", "out", "--web", "true", "--debug:custom-hive", "hive",
            }));
    }
}
