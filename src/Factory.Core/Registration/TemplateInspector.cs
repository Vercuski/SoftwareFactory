using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Factory.Core.Registration;

/// <summary>
/// Reads a template package and reports what it is missing to be a factory style. It only reads files from the
/// package; nothing in it runs.
/// </summary>
/// <param name="factoryRepository">The factory's repository, as <c>owner/name</c>, whose workflows pipelines call.</param>
public sealed partial class TemplateInspector(string factoryRepository)
{
    /// <summary>The target framework the factory's services use.</summary>
    public const string TargetFramework = "net11.0";

    private const string RunScriptAction = "3A7C4B45-1F5D-4A30-959A-51B88E82B5D2";
    private const int MaxEntries = 20_000;
    private const long MaxUnpackedBytes = 500L * 1024 * 1024;
    private const int MaxTextBytes = 2 * 1024 * 1024;

    // Post-actions that show text or open a file in an editor, and so do nothing in the portal.
    private static readonly HashSet<string> PassiveActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "AC1156F7-BB77-4DB8-B28F-24EEBCCA1E5C", "84C0DA21-51C8-4541-9940-6CA19AF04EE6",
    };

    // Options of `dotnet new` itself: a template parameter by one of these names gets the prefix "param:".
    private static readonly HashSet<string> ReservedOptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "name", "output", "dry-run", "force", "no-update-check", "project", "language", "type", "help", "diagnostics", "verbosity",
    };

    private static readonly HashSet<string> DotnetNewCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "create", "install", "uninstall", "update", "search", "list", "details",
    };

    private static readonly JsonDocumentOptions TemplateJsonOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Inspects a package.</summary>
    /// <param name="packageId">The package ID.</param>
    /// <param name="version">The package version.</param>
    /// <param name="package">The <c>.nupkg</c>.</param>
    /// <returns>What was read, and the findings.</returns>
    public TemplateInspection Inspect(string packageId, string version, byte[] package)
    {
        List<TemplateFinding> findings = [];
        try
        {
            using MemoryStream stream = new(package, writable: false);
            using ZipArchive zip = new(stream, ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxEntries || zip.Entries.Sum(entry => entry.Length) > MaxUnpackedBytes)
            {
                findings.Add(Required("Package", "The package is too large to be a service template.", $"Keep it under {MaxEntries} files and {MaxUnpackedBytes / (1024 * 1024)} MB unpacked."));
                return Unusable(packageId, version, findings);
            }

            CheckPackageType(zip, findings);
            return FindTemplate(zip, findings) is { } template
                ? InspectTemplate(packageId, version, zip, template, findings)
                : Unusable(packageId, version, findings);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException or XmlException or InvalidOperationException or FormatException)
        {
            findings.Add(Required("Package", $"The package cannot be read: {exception.Message}", "Pack the template again with dotnet pack."));
            return Unusable(packageId, version, findings);
        }
    }

    private static TemplateInspection Unusable(string packageId, string version, List<TemplateFinding> findings) =>
        new(packageId, version, null, [], [], false, findings);

    private static TemplateFinding Pass(string check, string detail) => new(FindingLevel.Pass, check, detail);

    private static TemplateFinding Recommended(string check, string detail, string fix) => new(FindingLevel.Recommended, check, detail, fix);

    private static TemplateFinding Required(string check, string detail, string fix) => new(FindingLevel.Required, check, detail, fix);

    private static void CheckPackageType(ZipArchive zip, List<TemplateFinding> findings)
    {
        ZipArchiveEntry? nuspec = zip.Entries.FirstOrDefault(entry =>
            !entry.FullName.Contains('/', StringComparison.Ordinal) && entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        bool isTemplate = nuspec is not null && XDocument.Parse(ReadText(nuspec)).Descendants()
            .Any(element => element.Name.LocalName == "packageType" && string.Equals((string?)element.Attribute("name"), "Template", StringComparison.OrdinalIgnoreCase));
        findings.Add(isTemplate
            ? Pass("Package type", "The package is marked as a template package.")
            : Recommended("Package type", "The package is not marked as a template package, so `dotnet new search` does not list it.", "Set <PackageType>Template</PackageType> in the package's project."));
    }

    private static Template? FindTemplate(ZipArchive zip, List<TemplateFinding> findings)
    {
        const string check = "Template";
        List<Template> templates = [];
        foreach (ZipArchiveEntry entry in zip.Entries.Where(entry => $"/{entry.FullName}".EndsWith("/.template.config/template.json", StringComparison.OrdinalIgnoreCase)))
        {
            using JsonDocument document = JsonDocument.Parse(ReadText(entry), TemplateJsonOptions);
            templates.Add(new Template(entry.FullName[..^".template.config/template.json".Length], document.RootElement.Clone()));
        }

        // A pack can also hold item templates, such as one feature slice; the factory creates the solution.
        Template[] solutions = [.. templates.Where(template => template.Kind == "solution")];
        Template[] candidates = solutions.Length > 0 ? solutions : [.. templates.Where(template => template.Kind != "item")];
        if (candidates is [Template only])
        {
            findings.Add(Pass(check, $"{Code(only.Text("name") ?? "The template")} creates a {only.Kind ?? "project"}."));
            return only;
        }

        findings.Add(candidates.Length == 0
            ? Required(check, "The package has no template that creates a solution or project.", "Add .template.config/template.json to the template's folder, with \"tags\": { \"type\": \"solution\" }, and pack it as content.")
            : Required(check, $"The package has {candidates.Length} templates, and the factory cannot tell which one to use: {string.Join(", ", candidates.Select(template => Code(template.ShortName ?? template.Root)))}.", "Pack one solution template per package."));
        return null;
    }

    private TemplateInspection InspectTemplate(string packageId, string version, ZipArchive zip, Template template, List<TemplateFinding> findings)
    {
        CheckNames(template, findings);
        CheckPaths(template, findings);
        bool passive = CheckPostActions(template, findings);
        IReadOnlyList<StyleOption> options = ReadOptions(zip, template, findings);
        List<ZipArchiveEntry> files = [.. zip.Entries.Where(entry => entry.FullName.StartsWith(template.Root, StringComparison.Ordinal))];
        CheckProjects(files, findings);
        IReadOnlyList<string> references = CheckFeatures(files, template.Root, options, findings);
        IReadOnlyList<TemplateSetting> settings = AppSettings.Read(
            files.Where(file => file.Name.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase)).Select(file => (file.FullName[template.Root.Length..], ReadText(file))), template.Text("sourceName"), findings);
        return new TemplateInspection(packageId, version, template.ShortName, options, references, passive, findings) { Settings = settings };
    }

    private static void CheckNames(Template template, List<TemplateFinding> findings)
    {
        // The short name becomes an argument of `dotnet new`, so it must not read as an option or a subcommand.
        findings.Add(template.ShortName is { } shortName && ShortName().IsMatch(shortName) && !DotnetNewCommands.Contains(shortName)
            ? Pass("Short name", $"`dotnet new {shortName}` creates it.")
            : Required("Short name", template.ShortName is null ? "The template has no short name." : $"The factory cannot pass the short name {Code(template.ShortName)} to `dotnet new`.", "Set \"shortName\" in template.json to letters, digits, dots and hyphens."));
        findings.Add(string.IsNullOrWhiteSpace(template.Text("sourceName"))
            ? Required("Service name", "The template has no sourceName, so every service would get the template's own project and namespace names.", "Set \"sourceName\" in template.json to the name its projects and namespaces start with.")
            : Pass("Service name", $"{Code(template.Text("sourceName")!)} is replaced by the service's name."));
    }

    private static void CheckPaths(Template template, List<TemplateFinding> findings)
    {
        if (template.Json.TryGetProperty("sources", out JsonElement sources) && TargetPaths(sources).Any(path => path.Replace('\\', '/').Split('/').Contains("..")
            || Path.IsPathRooted(path) || path.Contains(':', StringComparison.Ordinal)))
        {
            findings.Add(Required("Output", "The template writes files outside the service's folder.", "Remove \"..\" and absolute paths from \"target\" and \"rename\" in template.json's sources."));
        }
    }

    private static IEnumerable<string> TargetPaths(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (string path in element.EnumerateArray().SelectMany(TargetPaths))
            {
                yield return path;
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                IEnumerable<string> paths = property.Name switch
                {
                    "target" when property.Value.ValueKind == JsonValueKind.String => [property.Value.GetString()!],
                    "rename" when property.Value.ValueKind == JsonValueKind.Object =>
                        property.Value.EnumerateObject().Where(rename => rename.Value.ValueKind == JsonValueKind.String).Select(rename => rename.Value.GetString()!),
                    "modifiers" => TargetPaths(property.Value),
                    _ => [],
                };
                foreach (string path in paths)
                {
                    yield return path;
                }
            }
        }
    }

    private static bool CheckPostActions(Template template, List<TemplateFinding> findings)
    {
        const string check = "Post-actions";
        string[] actions = template.Json.TryGetProperty("postActions", out JsonElement list) && list.ValueKind == JsonValueKind.Array
            ? [.. list.EnumerateArray().Select(action => action.TryGetProperty("actionId", out JsonElement id) ? id.ToString().Trim('{', '}') : string.Empty)]
            : [];
        if (actions.Contains(RunScriptAction, StringComparer.OrdinalIgnoreCase))
        {
            findings.Add(Required(check, "The template runs a script after it creates a service. The factory never allows that.", "Remove the script post-action, or move what it does into the template's files."));
            return false;
        }

        bool passive = actions.All(PassiveActions.Contains);
        findings.Add(Pass(check, passive
            ? "The template runs nothing after it creates a service."
            : "The template has post-actions, such as a restore, that run after it creates a service."));
        return passive;
    }

    private static List<StyleOption> ReadOptions(ZipArchive zip, Template template, List<TemplateFinding> findings)
    {
        List<StyleOption> options = [];
        if (template.Json.TryGetProperty("symbols", out JsonElement symbols) && symbols.ValueKind == JsonValueKind.Object)
        {
            Dictionary<string, (string? LongName, bool Hidden)> host = ReadHostNames(zip, template);
            foreach (JsonProperty symbol in symbols.EnumerateObject())
            {
                if (symbol.Value.ValueKind != JsonValueKind.Object || Text(symbol.Value, "type") != "parameter"
                    || symbol.Name is "name" or "type" or "language")
                {
                    continue;
                }

                (string? longName, bool hidden) = host.GetValueOrDefault(symbol.Name);
                string bare = string.IsNullOrWhiteSpace(longName) ? symbol.Name : longName;
                string name = "--" + (ReservedOptions.Contains(bare) ? "param:" + bare : bare);
                (StyleOption? option, string? problem) = ReadOption(name, symbol.Value);
                bool required = symbol.Value.TryGetProperty("isRequired", out JsonElement isRequired) && string.Equals(isRequired.ToString(), "true", StringComparison.OrdinalIgnoreCase);
                if (hidden && !required)
                {
                    continue;
                }

                if (option is not null)
                {
                    options.Add(option);
                }
                else if (required)
                {
                    findings.Add(Required("Options", $"{Code(name)} must be given, but {problem}.", "Give it a \"defaultValue\", or make it a \"bool\" or a \"choice\" with a default."));
                }
                else
                {
                    findings.Add(Recommended("Options", $"The create form leaves out {Code(name)}, because {problem}. Services get the template's default.", "Make it a \"bool\" or a \"choice\" with a default to offer it."));
                }
            }
        }

        if (options.GroupBy(option => option.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1) is { } twice)
        {
            findings.Add(Required("Options", $"Two options are named {Code(twice.Key)}.", "Give each a \"longName\" of its own in dotnetcli.host.json."));
        }

        findings.Add(Pass("Options", options.Count == 0 ? "The template has no options to choose from." : $"The create form offers {options.Count}: {string.Join(", ", options.Select(option => Code(option.Name)))}."));
        return options;
    }

    private static (StyleOption? Option, string? Problem) ReadOption(string name, JsonElement symbol)
    {
        if (!OptionName().IsMatch(name))
        {
            return (null, "its name has characters the factory does not pass on");
        }

        string? defaultValue = symbol.TryGetProperty("defaultValue", out JsonElement value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : null;
        switch (Text(symbol, "datatype")?.ToUpperInvariant())
        {
            case "BOOL":
                return (new StyleOption(name, "true|false", string.Equals(defaultValue, "true", StringComparison.OrdinalIgnoreCase) ? "true" : "false"), null);

            case "CHOICE":
                string[] choices = symbol.TryGetProperty("choices", out JsonElement list) && list.ValueKind == JsonValueKind.Array
                    ? [.. list.EnumerateArray().Select(choice => Text(choice, "choice")).OfType<string>()]
                    : [];
                if (choices.Length == 0 || choices.Any(choice => !ChoiceValue().IsMatch(choice)))
                {
                    return (null, "its choices are missing or have characters the factory does not pass on");
                }

                string? match = choices.FirstOrDefault(choice => string.Equals(choice, defaultValue, StringComparison.OrdinalIgnoreCase));
                return match is null
                    ? (null, "it has no default that is one of its choices")
                    : (new StyleOption(name, string.Join('|', choices), match), null);

            default:
                return (null, $"it takes free text ({Code(Text(symbol, "datatype") ?? "string")}), and the factory only offers true/false and fixed choices");
        }
    }

    // dotnetcli.host.json renames options for the command line and can hide them.
    private static Dictionary<string, (string? LongName, bool Hidden)> ReadHostNames(ZipArchive zip, Template template)
    {
        Dictionary<string, (string?, bool)> names = new(StringComparer.Ordinal);
        if (zip.Entries.FirstOrDefault(entry => string.Equals(entry.FullName, template.Root + ".template.config/dotnetcli.host.json", StringComparison.OrdinalIgnoreCase)) is not { } file)
        {
            return names;
        }

        using JsonDocument host = JsonDocument.Parse(ReadText(file), TemplateJsonOptions);
        if (host.RootElement.TryGetProperty("symbolInfo", out JsonElement symbols) && symbols.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty symbol in symbols.EnumerateObject().Where(symbol => symbol.Value.ValueKind == JsonValueKind.Object))
            {
                names[symbol.Name] = (Text(symbol.Value, "longName"), string.Equals(symbol.Value.TryGetProperty("isHidden", out JsonElement hidden) ? hidden.ToString() : null, "true", StringComparison.OrdinalIgnoreCase));
            }
        }

        return names;
    }

    private static void CheckProjects(List<ZipArchiveEntry> files, List<TemplateFinding> findings)
    {
        List<string> projects = [.. files.Where(file => file.Name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)).Select(ReadText)];
        if (projects.Count == 0)
        {
            findings.Add(Required("Projects", "The template has no C# project.", "Add the solution's projects to the template."));
            return;
        }

        IEnumerable<string> shared = files.Where(file => file.Name.Equals("Directory.Build.props", StringComparison.OrdinalIgnoreCase)).Select(ReadText);
        List<string> frameworks = [.. projects.Concat(shared).SelectMany(text => Frameworks().Matches(text)).SelectMany(match => match.Groups[1].Value.Split(';')).Distinct(StringComparer.OrdinalIgnoreCase)];
        findings.Add(frameworks.Contains(TargetFramework, StringComparer.OrdinalIgnoreCase)
            ? Pass("Target framework", $"The projects target {TargetFramework}.")
            : Recommended("Target framework", frameworks.Count == 0 ? "No target framework was found in the projects." : $"The projects target {string.Join(", ", frameworks.Select(Code))}.", $"Target {TargetFramework}, as the factory's other services do."));
        findings.Add(projects.Any(text => text.Contains("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase))
            ? Pass("Tests", "The template has a test project.")
            : Recommended("Tests", "The template has no test project, so the factory can check only that a service builds.", "Add a test project that references Microsoft.NET.Test.Sdk."));
    }

    private IReadOnlyList<string> CheckFeatures(List<ZipArchiveEntry> files, string root, IReadOnlyList<StyleOption> options, List<TemplateFinding> findings)
    {
        Feature("Delivery pipeline", "--ci", ["none", "github"], "none", "Services get no pipeline from the factory's reusable workflows, and their scorecard warns about it.");
        Feature("CodeQL switch", "--codeql", ["true", "false"], "true", "The CodeQL scan cannot be turned off for private repositories without GitHub Advanced Security.");
        Feature("Agent files", "--agents", ["none", "generic", "claude"], "none", "Services get no AGENTS.md or factory MCP server, and their scorecard warns about it.");
        Feature("Shared packages", "--shared-packages", ["true", "false"], "false", "Services cannot use the Vercuski.BuildingBlocks packages.");
        Feature("Source generators and analyzers", "--source-generators", ["true", "false"], "false", "The factory's architecture rules (VBB) do not check these services.");
        Feature("Aspire", "--aspire", ["true", "false"], "false", "Services have no Aspire AppHost to start them with their dependencies.");

        Regex uses = new(
            $@"^\s*(?:-\s+)?uses:\s*['""]?{Regex.Escape(factoryRepository)}/\.github/workflows/[\w.-]+@(?<ref>[^\s'""#]+)",
            RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));
        return [.. files
            .Where(file => file.FullName.StartsWith(root + ".github/workflows/", StringComparison.OrdinalIgnoreCase))
            .SelectMany(file => uses.Matches(ReadText(file)))
            .Select(match => match.Groups["ref"].Value)
            .Distinct(StringComparer.Ordinal)];

        void Feature(string check, string name, string[] values, string defaultValue, string without)
        {
            StyleOption? option = options.FirstOrDefault(option => option.Name == name);
            findings.Add(option is not null && values.All(option.AllowedValues.Contains) && option.Default == defaultValue
                ? Pass(check, $"{Code(name)} is there.")
                : Recommended(
                    check,
                    option is null ? $"There is no {Code(name)} option. {without}" : $"{Code(name)} is there, but takes {Code(option.Values)} with the default {Code(option.Default)}.",
                    $"Add the option {name} with the values {string.Join(", ", values)} and the default {defaultValue}. The factory's own templates show how."));
        }
    }

    private static string ReadText(ZipArchiveEntry entry)
    {
        // The length in the zip's directory is only a claim, so the read is limited too.
        using Stream stream = entry.Open();
        byte[] buffer = new byte[Math.Min(entry.Length, MaxTextBytes) + 1];
        int length = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        if (length > MaxTextBytes || length > entry.Length)
        {
            throw new InvalidDataException($"{entry.FullName} is too large.");
        }

        using StreamReader reader = new(new MemoryStream(buffer, 0, length), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    // The package's own words, kept to one short line and out of the surrounding Markdown.
    private static string Code(string value)
    {
        string line = string.Concat(value.Select(c => char.IsControl(c) || c == '`' ? ' ' : c)).Trim();
        return $"`{(line.Length > 120 ? line[..120] + "..." : line)}`";
    }

    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._+-]{0,99}\z")]
    private static partial Regex ShortName();

    [GeneratedRegex(@"\A--[A-Za-z0-9_][A-Za-z0-9_.:-]{0,99}\z")]
    private static partial Regex OptionName();

    [GeneratedRegex(@"\A[A-Za-z0-9_.][A-Za-z0-9_.+#-]{0,99}\z")]
    private static partial Regex ChoiceValue();

    [GeneratedRegex(@"<TargetFrameworks?(?:\s[^>]*)?>\s*([^<$]+?)\s*</TargetFrameworks?>")]
    private static partial Regex Frameworks();

    private sealed record Template(string Root, JsonElement Json)
    {
        public string? Kind => Json.ValueKind == JsonValueKind.Object && Json.TryGetProperty("tags", out JsonElement tags) ? TemplateInspector.Text(tags, "type") : null;

        // One short name, or a list of them, of which the first is the main one.
        public string? ShortName
        {
            get
            {
                if (Json.ValueKind != JsonValueKind.Object || !Json.TryGetProperty("shortName", out JsonElement value))
                {
                    return null;
                }

                JsonElement first = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().FirstOrDefault() : value;
                return first.ValueKind == JsonValueKind.String ? first.GetString() : null;
            }
        }

        public string? Text(string name) => TemplateInspector.Text(Json, name);
    }
}
