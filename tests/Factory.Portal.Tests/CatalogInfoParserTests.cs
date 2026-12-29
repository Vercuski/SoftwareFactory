using Factory.Core;
using Factory.Portal.Catalog;
using Factory.Tests;

namespace Factory.Portal.Tests;

[TestFixture]
internal sealed class CatalogInfoParserTests
{
    [Test]
    public void What_the_factory_writes_reads_back_the_same()
    {
        Style style = SampleStyles.Catalog.Find("onion")!;
        CatalogInfo written = CatalogInfo.ForNewService(style, "Shop.Billing", ["--web", "true", "--name", "a \"b\" c"]);

        CatalogParseResult read = CatalogInfoParser.Parse(written.ToYaml());

        Assert.That(read.Error, Is.Null);
        CatalogInfo info = read.Info!;
        Assert.That(info.Name, Is.EqualTo(written.Name));
        Assert.That(info.Title, Is.EqualTo(written.Title));
        Assert.That(info.Description, Is.EqualTo(written.Description));
        Assert.That(info.Annotations, Is.EquivalentTo(written.Annotations));
        Assert.That(info.Tags, Is.EqualTo(written.Tags));
        Assert.That((info.Type, info.Lifecycle, info.Owner), Is.EqualTo((written.Type, written.Lifecycle, written.Owner)));
        Assert.That(info.TemplateVersion, Is.EqualTo(style.Version));
    }

    [Test]
    public void A_backstage_file_with_several_entities_gives_its_component()
    {
        const string yaml = """
            apiVersion: backstage.io/v1alpha1
            kind: API
            metadata:
              name: orders-api
            ---
            apiVersion: backstage.io/v1alpha1
            kind: Component
            metadata:
              name: orders
              annotations:
                github.com/project-slug: acme/orders
              links:
                - url: https://example.com
            spec:
              type: service
              lifecycle: production
              owner: group:default/shop
              providesApis: [orders-api]
            """;

        CatalogInfo info = CatalogInfoParser.Parse(yaml).Info!;

        Assert.That(info.Name, Is.EqualTo("orders"));
        Assert.That(info.ProjectSlug, Is.EqualTo("acme/orders"));
        Assert.That(info.Owner, Is.EqualTo("group:default/shop"));
        Assert.That(info.Lifecycle, Is.EqualTo("production"));
        Assert.That(info.Style, Is.Null);
    }

    [TestCase("kind: Component\nmetadata:\n  name: x", "apiVersion")]
    [TestCase("apiVersion: backstage.io/v1alpha1\nkind: System\nmetadata:\n  name: x", "kind is 'System'")]
    [TestCase("apiVersion: backstage.io/v1alpha1\nkind: Component\nmetadata:\n  title: x", "metadata.name")]
    [TestCase("apiVersion: [unclosed", "not valid YAML")]
    [TestCase("", "no entity")]
    public void A_file_that_is_not_a_component_is_explained(string yaml, string message)
    {
        CatalogParseResult result = CatalogInfoParser.Parse(yaml);

        Assert.That(result.Info, Is.Null);
        Assert.That(result.Error, Does.Contain(message));
    }
}
