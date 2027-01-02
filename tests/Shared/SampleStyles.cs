using Factory.Core;

namespace Factory.Tests;

/// <summary>
/// The factory's own four templates, as a catalog for tests. The factory ships with none registered, so a test that
/// needs a style takes it from here. eng/verify-templates.ps1 verifies these too.
/// </summary>
internal static class SampleStyles
{
    /// <summary>Gets the catalog with vsca, onion, eda and microservice.</summary>
    public static StyleCatalog Catalog { get; } = Read();

    /// <summary>Gets its styles, for test cases.</summary>
    public static IEnumerable<Style> Styles => Catalog.Styles;

    private static StyleCatalog Read()
    {
        using Stream stream = typeof(SampleStyles).Assembly.GetManifestResourceStream("sample-styles.json")!;
        using StreamReader reader = new(stream);
        return StyleCatalog.Parse(reader.ReadToEnd());
    }
}
