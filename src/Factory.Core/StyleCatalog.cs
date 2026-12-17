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

    /// <summary>Reads the catalog embedded in this assembly.</summary>
    /// <returns>The catalog.</returns>
    public static StyleCatalog Load()
    {
        using Stream stream = typeof(StyleCatalog).Assembly.GetManifestResourceStream("templates.json")
            ?? throw new InvalidOperationException("The embedded templates.json is missing.");
        return JsonSerializer.Deserialize<StyleCatalog>(stream, SerializerOptions)
            ?? throw new InvalidOperationException("The embedded templates.json is empty.");
    }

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
