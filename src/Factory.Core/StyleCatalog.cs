using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Factory.Core;

/// <summary>A template option, as listed in templates.json.</summary>
/// <param name="Name">The option as `dotnet new` takes it, for example <c>--database</c>.</param>
/// <param name="Values">The allowed values, separated by <c>|</c>.</param>
/// <param name="Default">The value the template uses when the option is not given.</param>
public sealed record StyleOption(string Name, string Values, string Default)
{
    /// <summary>Gets the allowed values.</summary>
    public IReadOnlyList<string> AllowedValues => Values.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Returns the allowed value that matches <paramref name="value"/>, ignoring case, or null.</summary>
    /// <param name="value">The value to look up.</param>
    /// <returns>The value as the template spells it, or null when it is not allowed.</returns>
    public string? Match(string value) =>
        AllowedValues.FirstOrDefault(allowed => string.Equals(allowed, value, StringComparison.OrdinalIgnoreCase));
}

/// <summary>An architecture style: a template pack pinned to one version.</summary>
/// <param name="Key">The key the factory uses, for example <c>vsca</c>.</param>
/// <param name="Name">The display name.</param>
/// <param name="Description">What the style produces.</param>
/// <param name="PackageId">The template pack's NuGet package ID.</param>
/// <param name="Version">The pinned version of the pack.</param>
/// <param name="ShortName">The template's `dotnet new` short name.</param>
/// <param name="Options">The template options the factory documents.</param>
public sealed record Style(
    string Key,
    string Name,
    string Description,
    string PackageId,
    string Version,
    string ShortName,
    IReadOnlyList<StyleOption> Options)
{
    /// <summary>Returns the option named <paramref name="name"/>, with or without its leading dashes, or null.</summary>
    /// <param name="name">The option name, for example <c>--database</c> or <c>database</c>.</param>
    /// <returns>The option, or null when the style has no such option.</returns>
    public StyleOption? FindOption(string name)
    {
        string bare = name.TrimStart('-');
        return Options.FirstOrDefault(option => string.Equals(option.Name.TrimStart('-'), bare, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Checks template options against this style's catalog entry and spells them the way the template does.
    /// </summary>
    /// <param name="options">The options, as option name (with or without dashes) to value.</param>
    /// <param name="normalized">The options as <c>--name</c> to allowed value, in catalog order, when they are valid.</param>
    /// <param name="error">Why the options are not valid, or null.</param>
    /// <returns>True when every option is one of the style's options with an allowed value.</returns>
    public bool TryNormalizeOptions(
        IEnumerable<KeyValuePair<string, string>> options,
        out IReadOnlyList<KeyValuePair<string, string>> normalized,
        out string? error)
    {
        Dictionary<string, string> found = new(StringComparer.Ordinal);
        foreach ((string key, string value) in options)
        {
            if (FindOption(key) is not { } option)
            {
                (normalized, error) = ([], $"'{key}' is not an option of the '{Key}' style. Its options are: {string.Join(", ", Options.Select(o => o.Name))}.");
                return false;
            }

            if (option.Match(value) is not { } allowed)
            {
                (normalized, error) = ([], $"'{value}' is not a value of {option.Name}. Use one of: {string.Join(", ", option.AllowedValues)}.");
                return false;
            }

            found[option.Name] = allowed;
        }

        normalized = [.. Options.Where(option => found.ContainsKey(option.Name)).Select(option => KeyValuePair.Create(option.Name, found[option.Name]))];
        error = null;
        return true;
    }
}

/// <summary>The architecture styles and pinned template versions, read from the embedded templates.json.</summary>
/// <param name="Styles">The styles.</param>
public sealed partial record StyleCatalog(IReadOnlyList<Style> Styles)
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    // The file is not embedded in HTML, so characters such as + stay readable.
    private static readonly JsonSerializerOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>What to say when no template is registered.</summary>
    public const string NothingRegistered = "No template is registered yet. Add one on the portal's \"Register a template\" page.";

    /// <summary>Gets a sentence with the styles to choose from, or that there are none yet.</summary>
    public string Choices => Styles.Count == 0 ? NothingRegistered : $"Choose one of: {string.Join(", ", Styles.Select(style => style.Key))}.";

    /// <summary>Reads the catalog embedded in this assembly.</summary>
    /// <returns>The catalog.</returns>
    public static StyleCatalog Load()
    {
        using Stream stream = typeof(StyleCatalog).Assembly.GetManifestResourceStream("templates.json")
            ?? throw new InvalidOperationException("The embedded templates.json is missing.");
        using StreamReader reader = new(stream);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>Reads a catalog in the format of <c>templates.json</c>.</summary>
    /// <param name="json">The file's text.</param>
    /// <returns>The catalog.</returns>
    /// <exception cref="FormatException">The text is not a usable catalog.</exception>
    public static StyleCatalog Parse(string json)
    {
        StyleCatalog? catalog;
        try
        {
            catalog = JsonSerializer.Deserialize<StyleCatalog>(json, SerializerOptions);
        }
        catch (JsonException exception)
        {
            throw new FormatException($"templates.json cannot be read: {exception.Message}", exception);
        }

        bool complete = catalog?.Styles is { } styles && styles.All(style =>
            style is { Key: not null, Name: not null, Description: not null, PackageId: not null, Version: not null, ShortName: not null, Options: not null }
            && style.Options.All(option => option is { Name: not null, Values: not null, Default: not null }));
        if (!complete)
        {
            throw new FormatException("templates.json has no list of styles, or a style without all of its fields.");
        }

        return catalog!.Styles.Select(style => style.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() == catalog.Styles.Count
            ? catalog
            : throw new FormatException("templates.json has the same style key more than once.");
    }

    /// <summary>
    /// Returns this catalog with <paramref name="style"/> in the place of the style with the same key, or at the end
    /// when there is none.
    /// </summary>
    /// <param name="style">The style.</param>
    /// <returns>The new catalog.</returns>
    public StyleCatalog With(Style style) =>
        Find(style.Key) is null
            ? new StyleCatalog([.. Styles, style])
            : new StyleCatalog([.. Styles.Select(existing => string.Equals(existing.Key, style.Key, StringComparison.OrdinalIgnoreCase) ? style : existing)]);

    /// <summary>
    /// Writes the catalog the way <c>templates.json</c> is laid out, with one option per line, so that a registration
    /// changes only the lines of its own style.
    /// </summary>
    /// <returns>The file's text, with <c>\n</c> line endings.</returns>
    public string ToJson() => Styles.Count == 0 ? "{\n  \"styles\": []\n}\n" : $"{{\n  \"styles\": [\n{string.Join(",\n", Styles.Select(StyleJson))}\n  ]\n}}\n";

    /// <summary>Writes one style as it appears in <c>templates.json</c>.</summary>
    /// <param name="style">The style.</param>
    /// <returns>The JSON object, indented by four spaces.</returns>
    public static string StyleJson(Style style)
    {
        StringBuilder json = new("    {\n");
        foreach ((string name, string value) in new[]
        {
            ("key", style.Key), ("name", style.Name), ("description", style.Description),
            ("packageId", style.PackageId), ("version", style.Version), ("shortName", style.ShortName),
        })
        {
            json.Append("      \"").Append(name).Append("\": ").Append(Quote(value)).Append(",\n");
        }

        json.Append("      \"options\": [");
        json.AppendJoin(',', style.Options.Select(option =>
            $"\n        {{ \"name\": {Quote(option.Name)}, \"values\": {Quote(option.Values)}, \"default\": {Quote(option.Default)} }}"));
        return json.Append(style.Options.Count == 0 ? "]\n    }" : "\n      ]\n    }").ToString();
    }

    private static string Quote(string value) => JsonSerializer.Serialize(value, WriterOptions);

    /// <summary>Returns the style with the key <paramref name="key"/>, ignoring case, or null.</summary>
    /// <param name="key">The style key.</param>
    /// <returns>The style, or null.</returns>
    public Style? Find(string key) =>
        Styles.FirstOrDefault(style => string.Equals(style.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether <paramref name="name"/> can name a service: dot-separated parts, each starting with a letter or
    /// underscore, then letters, digits, underscores or hyphens. It becomes the solution, project and namespace
    /// prefix.
    /// </summary>
    /// <param name="name">The proposed name.</param>
    /// <returns>True when the name is valid.</returns>
    public static bool IsValidServiceName(string name) => ServiceName().IsMatch(name);

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_-]*(\.[A-Za-z_][A-Za-z0-9_-]*)*\z")]
    private static partial Regex ServiceName();
}
