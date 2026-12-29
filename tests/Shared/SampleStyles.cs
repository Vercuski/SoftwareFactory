using Factory.Core;

namespace Factory.Tests;

/// <summary>
/// The factory's own three templates, as a catalog for tests. The shipped <c>templates.json</c> holds whatever is
/// registered, which can be nothing, so a test that needs a style takes it from here.
/// </summary>
internal static class SampleStyles
{
    /// <summary>Gets the catalog with vsca, onion and eda.</summary>
    public static StyleCatalog Catalog { get; } = Read();

    /// <summary>
    /// Gets every sample style and every style in the shipped catalog, so that tests against the real packages cover a
    /// template from the pull request that registers it on.
    /// </summary>
    public static IEnumerable<Style> SampleAndShipped =>
        Catalog.Styles.Concat(StyleCatalog.Load().Styles).DistinctBy(StyleCatalog.StyleJson);

    private static StyleCatalog Read()
    {
        using Stream stream = typeof(SampleStyles).Assembly.GetManifestResourceStream("sample-styles.json")!;
        using StreamReader reader = new(stream);
        return StyleCatalog.Parse(reader.ReadToEnd());
    }
}
