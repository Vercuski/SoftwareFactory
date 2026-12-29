using Factory.Core;
using Factory.Tests;
using NUnit.Framework;

namespace Factory.Cli.Tests;

// Factory.Core has no test project of its own; its catalog entry is tested with the command that writes it.
[TestFixture]
internal sealed class CatalogInfoTests
{
    private static readonly StyleCatalog Catalog = SampleStyles.Catalog;

    private static Style Vsca => Catalog.Find("vsca")!;

    [TestCase("Shop.Orders", "shop-orders")]
    [TestCase("_Orders-2", "orders-2")]
    [TestCase("Acme.Billing_Api", "acme-billing-api")]
    [TestCase("___", "service")]
    public void Entity_names_are_lower_case_with_hyphens(string serviceName, string entityName) =>
        Assert.That(CatalogInfo.ToEntityName(serviceName), Is.EqualTo(entityName));

    [Test]
    public void Entity_names_are_at_most_63_characters()
    {
        string name = CatalogInfo.ToEntityName(string.Join('.', Enumerable.Repeat("Abcdefghi", 10)));

        Assert.That(name, Has.Length.LessThanOrEqualTo(63));
        Assert.That(name, Does.Not.EndWith("-"));
    }

    [Test]
    public void A_new_service_records_its_style_template_and_options()
    {
        CatalogInfo info = CatalogInfo.ForNewService(Vsca, "Shop.Orders", ["--ci", "github", "--database", "PostgreSql"]);

        Assert.That(info.Name, Is.EqualTo("shop-orders"));
        Assert.That(info.Title, Is.EqualTo("Shop.Orders"));
        Assert.That(info.Style, Is.EqualTo("vsca"));
        Assert.That(info.TemplateVersion, Is.EqualTo(Vsca.Version));
        Assert.That(info.Annotations[CatalogInfo.TemplateAnnotation], Is.EqualTo(Vsca.PackageId));
        Assert.That(info.TemplateOptions, Is.EqualTo("--ci github --database PostgreSql"));
        Assert.That(info.Type, Is.EqualTo("service"));
        Assert.That(info.Owner, Is.EqualTo(CatalogInfo.UnknownOwner));
    }

    [Test]
    public void A_service_with_default_options_has_no_options_annotation() =>
        Assert.That(CatalogInfo.ForNewService(Vsca, "Shop.Orders", []).TemplateOptions, Is.Null);

    [Test]
    public void The_yaml_quotes_values_that_would_change_type_or_meaning()
    {
        string yaml = CatalogInfo.ForNewService(Vsca, "Shop.Orders", ["--name", "a \"quoted\" value"]).ToYaml().ReplaceLineEndings("\n");

        Assert.That(yaml, Does.Contain("apiVersion: backstage.io/v1alpha1\nkind: Component\n"));
        Assert.That(yaml, Does.Contain($"vercuski.dev/template-version: \"{Vsca.Version}\""));
        Assert.That(yaml, Does.Contain("vercuski.dev/template-options: \"--name \\\"a \\\\\\\"quoted\\\\\\\" value\\\"\""));
        Assert.That(yaml, Does.Contain("  name: shop-orders"));
    }

    [Test]
    public async Task Writing_keeps_a_file_that_is_already_there()
    {
        string folder = Directory.CreateTempSubdirectory("factory-catalog-").FullName;
        try
        {
            CatalogInfo info = CatalogInfo.ForNewService(Vsca, "Shop.Orders", []);
            Assert.That(await info.WriteAsync(folder), Is.True);
            await File.WriteAllTextAsync(Path.Combine(folder, CatalogInfo.FileName), "kept");

            Assert.That(await info.WriteAsync(folder), Is.False);
            Assert.That(await File.ReadAllTextAsync(Path.Combine(folder, CatalogInfo.FileName)), Is.EqualTo("kept"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public void Options_are_checked_and_spelled_as_the_template_does()
    {
        bool valid = Vsca.TryNormalizeOptions(
            [KeyValuePair.Create("database", "postgresql"), KeyValuePair.Create("--ci", "GitHub")],
            out IReadOnlyList<KeyValuePair<string, string>> options,
            out string? error);

        Assert.That(valid, Is.True);
        Assert.That(error, Is.Null);

        // In catalog order: --database comes before --ci.
        Assert.That(options, Is.EqualTo(new[] { KeyValuePair.Create("--database", "PostgreSql"), KeyValuePair.Create("--ci", "github") }));
    }

    [TestCase("--hexagonal", "true", "is not an option")]
    [TestCase("--database", "Oracle", "is not a value of --database")]
    public void Invalid_options_are_explained(string name, string value, string message)
    {
        bool valid = Vsca.TryNormalizeOptions([KeyValuePair.Create(name, value)], out IReadOnlyList<KeyValuePair<string, string>> options, out string? error);

        Assert.That(valid, Is.False);
        Assert.That(options, Is.Empty);
        Assert.That(error, Does.Contain(message));
    }
}
