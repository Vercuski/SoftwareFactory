using System.Text.Json;
using System.Text.RegularExpressions;

namespace Factory.Core.Registration;

/// <summary>Finds the configuration values a template's services need in its <c>appsettings.json</c> files.</summary>
public static partial class AppSettings
{
    /// <summary>The longest name of a setting.</summary>
    public const int MaxNameLength = 200;

    private const string Check = "Configuration";

    // What ASP.NET Core itself reads, which is the same for every service and has working defaults.
    private static readonly string[] FrameworkSections = ["Logging", "AllowedHosts", "Kestrel"];

    private static readonly JsonDocumentOptions JsonOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>
    /// Reads the settings. A template keeps the lines of its other options in comments, so these are the settings of
    /// its default options. When two projects have one setting, the first value counts.
    /// </summary>
    /// <param name="files">The <c>appsettings.json</c> files, as path and text.</param>
    /// <param name="sourceName">The name that the service's own replaces, or null. A value with it differs per service, so it is no default.</param>
    /// <param name="findings">The report, which gets a line about them.</param>
    /// <returns>The settings.</returns>
    public static IReadOnlyList<TemplateSetting> Read(IEnumerable<(string Path, string Text)> files, string? sourceName, ICollection<TemplateFinding> findings)
    {
        Dictionary<string, TemplateSetting> settings = new(StringComparer.OrdinalIgnoreCase);
        List<string> unreadable = [];
        foreach ((string path, string text) in files)
        {
            // An Aspire AppHost only starts the service on a developer's machine.
            if (path.Split('/').Any(folder => folder.EndsWith(".AppHost", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(text, JsonOptions);
                Add(settings, string.Empty, document.RootElement, sourceName);
            }
            catch (JsonException)
            {
                unreadable.Add(path);
            }
        }

        if (unreadable.Count > 0)
        {
            findings.Add(new TemplateFinding(FindingLevel.NotChecked, Check, $"Not valid JSON before the template is applied, so add its settings by hand: {string.Join(", ", unreadable)}."));
        }

        if (settings.Count > 0)
        {
            findings.Add(new TemplateFinding(FindingLevel.Pass, Check, $"Services read {settings.Count} setting{(settings.Count == 1 ? string.Empty : "s")} from appsettings.json: {string.Join(", ", settings.Keys)}."));
        }

        return [.. settings.Values];
    }

    /// <summary>Whether <paramref name="name"/> can be a .NET configuration key.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when it can.</returns>
    public static bool IsValidName(string name) => name.Length <= MaxNameLength && SettingName().IsMatch(name);

    /// <summary>Whether a setting probably holds a credential. Connection strings count, because most have a password.</summary>
    /// <param name="name">The setting's name.</param>
    /// <returns>True when it probably does.</returns>
    public static bool LooksSecret(string name) =>
        name.StartsWith("ConnectionStrings:", StringComparison.OrdinalIgnoreCase) || SecretName().IsMatch(name[(name.LastIndexOf(':') + 1)..]);

    private static void Add(Dictionary<string, TemplateSetting> settings, string name, JsonElement value, string? sourceName)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in value.EnumerateObject())
                {
                    if (name.Length > 0 || !FrameworkSections.Contains(property.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        Add(settings, name.Length == 0 ? property.Name : $"{name}:{property.Name}", property.Value, sourceName);
                    }
                }

                break;

            case JsonValueKind.Array:
                int index = 0;
                foreach (JsonElement item in value.EnumerateArray())
                {
                    Add(settings, $"{name}:{index++}", item, sourceName);
                }

                break;

            default:
                // .NET reads JSON's true as "True".
                string text = value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean().ToString() : value.ToString();
                if (IsValidName(name))
                {
                    bool missing = string.IsNullOrWhiteSpace(text) || Placeholder().IsMatch(text);
                    bool perService = !string.IsNullOrWhiteSpace(sourceName) && text.Contains(sourceName, StringComparison.OrdinalIgnoreCase);
                    settings.TryAdd(name, new TemplateSetting(name, missing || perService ? null : text, missing, LooksSecret(name)));
                }

                break;
        }
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_.-]+(:[A-Za-z0-9_.-]+)*\z")]
    private static partial Regex SettingName();

    [GeneratedRegex("password|secret|token|api-?_?key|access-?_?key|credential|connectionstring", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecretName();

    // Such as Password=<password>.
    [GeneratedRegex("<[A-Za-z][^<>]*>")]
    private static partial Regex Placeholder();
}
