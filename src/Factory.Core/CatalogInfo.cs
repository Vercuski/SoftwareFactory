using System.Globalization;
using System.Text;

namespace Factory.Core;

/// <summary>
/// A service's entry in a software catalog: the <c>catalog-info.yaml</c> at the root of its repository, in Backstage's
/// Component format (https://backstage.io/docs/features/software-catalog/descriptor-format), so that Backstage can
/// read it too. The factory writes it when it creates a service, and the portal lists the repositories that have one.
/// </summary>
/// <param name="Name">The entity name: letters, digits and <c>-_.</c>, at most 63 characters, for example <c>shop-orders</c>.</param>
/// <param name="Title">The display name, for example <c>Shop.Orders</c>, or null.</param>
/// <param name="Description">What the service does, or null.</param>
/// <param name="Annotations">The annotations, such as the factory style and template version.</param>
/// <param name="Tags">The tags.</param>
/// <param name="Type">The component type, for example <c>service</c>.</param>
/// <param name="Lifecycle">The lifecycle stage, for example <c>experimental</c> or <c>production</c>.</param>
/// <param name="Owner">The owning team or user, as a Backstage entity reference.</param>
public sealed record CatalogInfo(
    string Name,
    string? Title,
    string? Description,
    IReadOnlyDictionary<string, string> Annotations,
    IReadOnlyList<string> Tags,
    string Type,
    string Lifecycle,
    string Owner)
{
    /// <summary>The file name, at the root of the repository.</summary>
    public const string FileName = "catalog-info.yaml";

    /// <summary>The Backstage API version the file declares.</summary>
    public const string ApiVersion = "backstage.io/v1alpha1";

    /// <summary>The entity kind the file declares.</summary>
    public const string Kind = "Component";

    /// <summary>The annotation with the factory style key, for example <c>vsca</c>.</summary>
    public const string StyleAnnotation = "vercuski.dev/factory-style";

    /// <summary>The annotation with the template pack's NuGet package ID.</summary>
    public const string TemplateAnnotation = "vercuski.dev/template";

    /// <summary>The annotation with the template version the service was created from.</summary>
    public const string TemplateVersionAnnotation = "vercuski.dev/template-version";

    /// <summary>The annotation with the template options the service was created with.</summary>
    public const string TemplateOptionsAnnotation = "vercuski.dev/template-options";

    /// <summary>Backstage's annotation for the GitHub repository, as <c>owner/name</c>.</summary>
    public const string ProjectSlugAnnotation = "github.com/project-slug";

    /// <summary>The owner written for a new service, until someone sets the real one.</summary>
    public const string UnknownOwner = "unknown";

    /// <summary>Gets the factory style key, or null.</summary>
    public string? Style => Annotation(StyleAnnotation);

    /// <summary>Gets the template version the service was created from, or null.</summary>
    public string? TemplateVersion => Annotation(TemplateVersionAnnotation);

    /// <summary>Gets the template options the service was created with, or null.</summary>
    public string? TemplateOptions => Annotation(TemplateOptionsAnnotation);

    /// <summary>Gets the GitHub repository, as <c>owner/name</c>, or null.</summary>
    public string? ProjectSlug => Annotation(ProjectSlugAnnotation);

    /// <summary>Describes a service that the factory is creating.</summary>
    /// <param name="style">The style it is created from.</param>
    /// <param name="serviceName">The service name, for example <c>Shop.Orders</c>.</param>
    /// <param name="templateArguments">The template options, as passed to `dotnet new`.</param>
    /// <returns>The entry.</returns>
    public static CatalogInfo ForNewService(Style style, string serviceName, IReadOnlyList<string> templateArguments)
    {
        Dictionary<string, string> annotations = new(StringComparer.Ordinal)
        {
            [StyleAnnotation] = style.Key,
            [TemplateAnnotation] = style.PackageId,
            [TemplateVersionAnnotation] = style.Version,
        };
        if (templateArguments.Count > 0)
        {
            annotations[TemplateOptionsAnnotation] = string.Join(' ', templateArguments.Select(QuoteArgument));
        }

        return new CatalogInfo(
            ToEntityName(serviceName),
            serviceName,
            $"{style.Name} service created by the Software Factory.",
            annotations,
            ["dotnet", style.Key],
            "service",
            "experimental",
            UnknownOwner);
    }

    /// <summary>
    /// Turns a service name into an entity name: lower case, with each run of other characters (such as the dots in
    /// <c>Shop.Orders</c>) replaced by one hyphen, at most 63 characters.
    /// </summary>
    /// <param name="serviceName">The service name.</param>
    /// <returns>The entity name, for example <c>shop-orders</c>.</returns>
    public static string ToEntityName(string serviceName)
    {
        StringBuilder name = new(serviceName.Length);
        foreach (char c in serviceName)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                name.Append(char.ToLowerInvariant(c));
            }
            else if (name.Length > 0 && name[^1] != '-')
            {
                name.Append('-');
            }
        }

        string result = name.ToString(0, Math.Min(name.Length, 63)).TrimEnd('-');
        return result.Length == 0 ? "service" : result;
    }

    /// <summary>Writes the entry as YAML.</summary>
    /// <returns>The contents of <c>catalog-info.yaml</c>.</returns>
    public string ToYaml()
    {
        StringBuilder yaml = new();
        yaml.AppendLine("# This service's entry in the software catalog, in Backstage's format. The Software Factory's portal lists");
        yaml.AppendLine("# the repositories that have one. Set spec.owner to the team or person who owns the service.");
        yaml.AppendLine(CultureInfo.InvariantCulture, $"apiVersion: {ApiVersion}");
        yaml.AppendLine(CultureInfo.InvariantCulture, $"kind: {Kind}");
        yaml.AppendLine("metadata:");
        yaml.AppendLine(CultureInfo.InvariantCulture, $"  name: {Quote(Name)}");
        if (Title is not null)
        {
            yaml.AppendLine(CultureInfo.InvariantCulture, $"  title: {Quote(Title)}");
        }

        if (Description is not null)
        {
            yaml.AppendLine(CultureInfo.InvariantCulture, $"  description: {Quote(Description)}");
        }

        if (Annotations.Count > 0)
        {
            yaml.AppendLine("  annotations:");
            foreach ((string key, string value) in Annotations)
            {
                yaml.AppendLine(CultureInfo.InvariantCulture, $"    {Quote(key)}: {Quote(value)}");
            }
        }

        if (Tags.Count > 0)
        {
            yaml.AppendLine("  tags:");
            foreach (string tag in Tags)
            {
                yaml.AppendLine(CultureInfo.InvariantCulture, $"    - {Quote(tag)}");
            }
        }

        yaml.AppendLine("spec:");
        yaml.AppendLine(CultureInfo.InvariantCulture, $"  type: {Quote(Type)}");
        yaml.AppendLine(CultureInfo.InvariantCulture, $"  lifecycle: {Quote(Lifecycle)}");
        yaml.AppendLine(CultureInfo.InvariantCulture, $"  owner: {Quote(Owner)}");
        return yaml.ToString();
    }

    /// <summary>Writes <c>catalog-info.yaml</c> into <paramref name="folder"/>, unless the folder already has one.</summary>
    /// <param name="folder">The service's root folder.</param>
    /// <param name="cancellationToken">A token that stops the write.</param>
    /// <returns>True when the file was written.</returns>
    public async Task<bool> WriteAsync(string folder, CancellationToken cancellationToken = default)
    {
        string path = Path.Combine(folder, FileName);
        if (File.Exists(path))
        {
            return false;
        }

        await File.WriteAllTextAsync(path, ToYaml(), cancellationToken).ConfigureAwait(false);
        return true;
    }

    private string? Annotation(string key) => Annotations.TryGetValue(key, out string? value) ? value : null;

    // A plain scalar when that is unambiguous, otherwise a double-quoted one.
    private static string Quote(string value)
    {
        bool plain = value.Length > 0
            && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/')
            && char.IsAsciiLetter(value[0])
            && value is not ("true" or "false" or "yes" or "no" or "on" or "off" or "null" or "y" or "n");
        if (plain)
        {
            return value;
        }

        StringBuilder quoted = new("\"", value.Length + 2);
        foreach (char c in value)
        {
            _ = c switch
            {
                '"' => quoted.Append("\\\""),
                '\\' => quoted.Append("\\\\"),
                '\n' => quoted.Append("\\n"),
                '\r' => quoted.Append("\\r"),
                '\t' => quoted.Append("\\t"),
                _ when char.IsControl(c) => quoted.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}"),
                _ => quoted.Append(c),
            };
        }

        return quoted.Append('"').ToString();
    }

    private static string QuoteArgument(string argument) =>
        argument.Length > 0 && !argument.Any(c => char.IsWhiteSpace(c) || c is '"' or '\'')
            ? argument
            : $"\"{argument.Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
}
