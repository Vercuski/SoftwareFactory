using Factory.Core;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Factory.Portal.Catalog;

/// <summary>The result of reading a <c>catalog-info.yaml</c>: the component, or why there is none.</summary>
/// <param name="Info">The component, or null.</param>
/// <param name="Error">Why the file could not be read as a component, or null.</param>
public sealed record CatalogParseResult(CatalogInfo? Info, string? Error);

/// <summary>Reads <c>catalog-info.yaml</c> files in Backstage's format.</summary>
public static class CatalogInfoParser
{
    private static readonly IDeserializer Deserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    /// <summary>
    /// Reads the first Component entity in <paramref name="yaml"/>. The file may hold several entities separated by
    /// <c>---</c>, as Backstage allows; the others are ignored.
    /// </summary>
    /// <param name="yaml">The file's text.</param>
    /// <returns>The component, or why there is none.</returns>
    public static CatalogParseResult Parse(string yaml)
    {
        try
        {
            Parser parser = new(new StringReader(yaml));
            parser.Consume<StreamStart>();
            string? firstError = null;
            while (parser.Accept<DocumentStart>(out _))
            {
                EntityDocument? entity = Deserializer.Deserialize<EntityDocument?>(parser);
                if (entity is null)
                {
                    continue;
                }

                (CatalogInfo? info, string? error) = ToCatalogInfo(entity);
                if (info is not null)
                {
                    return new CatalogParseResult(info, null);
                }

                firstError ??= error;
            }

            return new CatalogParseResult(null, firstError ?? "The file has no entity in it.");
        }
        catch (YamlException exception)
        {
            return new CatalogParseResult(null, $"The file is not valid YAML: {exception.Message}");
        }
    }

    private static (CatalogInfo? Info, string? Error) ToCatalogInfo(EntityDocument entity)
    {
        if (entity.ApiVersion is null || !entity.ApiVersion.StartsWith("backstage.io/", StringComparison.Ordinal))
        {
            return (null, $"apiVersion is '{entity.ApiVersion}', not {CatalogInfo.ApiVersion}.");
        }

        if (!string.Equals(entity.Kind, CatalogInfo.Kind, StringComparison.OrdinalIgnoreCase))
        {
            return (null, $"kind is '{entity.Kind}', not {CatalogInfo.Kind}.");
        }

        if (string.IsNullOrWhiteSpace(entity.Metadata?.Name))
        {
            return (null, "metadata.name is missing.");
        }

        EntityMetadata metadata = entity.Metadata;
        EntitySpec spec = entity.Spec ?? new EntitySpec();
        return (new CatalogInfo(
            metadata.Name,
            metadata.Title,
            metadata.Description,
            metadata.Annotations ?? new Dictionary<string, string>(StringComparer.Ordinal),
            metadata.Tags ?? [],
            spec.Type ?? "unknown",
            spec.Lifecycle ?? "unknown",
            spec.Owner ?? CatalogInfo.UnknownOwner), null);
    }

    // YamlDotNet fills these through their setters.
    private sealed class EntityDocument
    {
        public string? ApiVersion { get; set; }

        public string? Kind { get; set; }

        public EntityMetadata? Metadata { get; set; }

        public EntitySpec? Spec { get; set; }
    }

    private sealed class EntityMetadata
    {
        public string? Name { get; set; }

        public string? Title { get; set; }

        public string? Description { get; set; }

        public Dictionary<string, string>? Annotations { get; set; }

        public List<string>? Tags { get; set; }
    }

    private sealed class EntitySpec
    {
        public string? Type { get; set; }

        public string? Lifecycle { get; set; }

        public string? Owner { get; set; }
    }
}
