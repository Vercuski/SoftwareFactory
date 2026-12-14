using System.Text.Json;

namespace Factory.Cli;

internal sealed record StyleOption(string Name, string Values, string Default);

internal sealed record Style(
    string Key,
    string Name,
    string Description,
    string PackageId,
    string Version,
    string ShortName,
    IReadOnlyList<StyleOption> Options);

/// <summary>The architecture styles and pinned template versions, read from the embedded templates.json.</summary>
internal sealed record StyleCatalog(IReadOnlyList<Style> Styles)
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public static StyleCatalog Load()
    {
        using Stream stream = typeof(StyleCatalog).Assembly.GetManifestResourceStream("templates.json")
            ?? throw new InvalidOperationException("The embedded templates.json is missing.");
        return JsonSerializer.Deserialize<StyleCatalog>(stream, SerializerOptions)
            ?? throw new InvalidOperationException("The embedded templates.json is empty.");
    }

    public Style? Find(string key) =>
        Styles.FirstOrDefault(style => string.Equals(style.Key, key, StringComparison.OrdinalIgnoreCase));
}
