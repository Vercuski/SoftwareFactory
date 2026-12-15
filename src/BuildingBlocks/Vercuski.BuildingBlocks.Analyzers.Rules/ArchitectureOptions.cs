using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Vercuski.BuildingBlocks.Analyzers;

/// <summary>
/// The rules, read from .editorconfig (or a global AnalyzerConfig) for the file being analyzed. Lists are
/// and the entries of a map are separated by commas, a map key from its values by ':', and alternatives by '|'
/// (.editorconfig treats ';' and '#' as the start of a comment). Types are matched by simple
/// name without generic arity, so <c>IRequestHandler</c> matches <c>IRequestHandler&lt;TRequest, TResponse&gt;</c>;
/// layers and namespaces are matched as whole namespace segments.
/// </summary>
internal sealed class ArchitectureOptions
{
    public const string LayersKey = "vbb_layers";
    public const string ForbiddenNamespacesKey = "vbb_forbidden_namespaces";
    public const string SlicesNamespaceKey = "vbb_slices_namespace";
    public const string SealedTypesKey = "vbb_sealed_types";
    public const string RequiredNamespacesKey = "vbb_required_namespaces";
    public const string RequiredSuffixesKey = "vbb_required_suffixes";
    public const string HandlerPortsKey = "vbb_handler_ports";

    // The defaults match the shapes both templates use. Anything can be changed or switched off (set it to an
    // empty value) in .editorconfig.
    private const string DefaultSlicesNamespace = "Features";
    private const string DefaultSealedTypes = "IEndpoint, ISliceHandler, IRequestHandler, Entity, IBaseOptionsConfig";
    private const string DefaultRequiredNamespaces = "IEndpoint: Features, ISliceHandler: Features";
    private const string DefaultRequiredSuffixes = "IEndpoint: Endpoint, ISliceHandler: Handler, IRequestHandler: Handler, AbstractValidator: Validator";
    private const string DefaultHandlerPorts =
        "ICommandHandler: ICommandDbContext | IBulkCommandDbContext | *CommandRepository, IQueryHandler: IQueryDbContext | *QueryRepository";

    private static readonly char[] Dot = { '.' };
    private static readonly char[] Colon = { ':' };

    private ArchitectureOptions(AnalyzerConfigOptions options)
    {
        Layers = ParseLayers(Get(options, LayersKey, string.Empty));
        ForbiddenNamespaces = ParseMap(Get(options, ForbiddenNamespacesKey, string.Empty), '|');
        SlicesNamespace = Segments(Get(options, SlicesNamespaceKey, DefaultSlicesNamespace));
        SealedTypes = ParseList(Get(options, SealedTypesKey, DefaultSealedTypes), ',');
        RequiredNamespaces = ParseMap(Get(options, RequiredNamespacesKey, DefaultRequiredNamespaces), '|');
        RequiredSuffixes = ParseMap(Get(options, RequiredSuffixesKey, DefaultRequiredSuffixes), '|');
        HandlerPorts = ParseMap(Get(options, HandlerPortsKey, DefaultHandlerPorts), '|');
    }

    /// <summary>Gets the layers from the innermost rank out; each rank may hold several peers.</summary>
    public ImmutableArray<ImmutableArray<string[]>> Layers { get; }

    /// <summary>Gets the namespaces each layer must not use.</summary>
    public ImmutableArray<KeyValuePair<string, ImmutableArray<string>>> ForbiddenNamespaces { get; }

    /// <summary>Gets the segments of the namespace whose children are slices, or none when slices are off.</summary>
    public string[] SlicesNamespace { get; }

    /// <summary>Gets the types whose implementations must be sealed.</summary>
    public ImmutableArray<string> SealedTypes { get; }

    /// <summary>Gets the namespace each type's implementations must be in.</summary>
    public ImmutableArray<KeyValuePair<string, ImmutableArray<string>>> RequiredNamespaces { get; }

    /// <summary>Gets the name suffix each type's implementations must have.</summary>
    public ImmutableArray<KeyValuePair<string, ImmutableArray<string>>> RequiredSuffixes { get; }

    /// <summary>Gets the ports each handler type must take, with '*' as a wildcard.</summary>
    public ImmutableArray<KeyValuePair<string, ImmutableArray<string>>> HandlerPorts { get; }

    public static ArchitectureOptions From(AnalyzerConfigOptions options) => new(options);

    /// <summary>Splits a namespace or a dotted layer name into its segments.</summary>
    public static string[] Segments(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? Array.Empty<string>()
            : value!.Split(Dot, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray();

    /// <summary>Returns where <paramref name="part"/> occurs as whole segments in <paramref name="whole"/>, or -1.</summary>
    public static int IndexOf(string[] whole, string[] part)
    {
        if (part.Length == 0)
        {
            return -1;
        }

        for (var i = 0; i + part.Length <= whole.Length; i++)
        {
            var match = true;
            for (var j = 0; j < part.Length && match; j++)
            {
                match = string.Equals(whole[i + j], part[j], StringComparison.Ordinal);
            }

            if (match)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Matches a name against a pattern in which '*' stands for any text.</summary>
    public static bool Matches(string name, string pattern)
    {
        var star = pattern.IndexOf('*');
        if (star < 0)
        {
            return string.Equals(name, pattern, StringComparison.Ordinal);
        }

        var prefix = pattern.Substring(0, star);
        var suffix = pattern.Substring(star + 1);
        return name.Length >= prefix.Length + suffix.Length
            && name.StartsWith(prefix, StringComparison.Ordinal)
            && name.EndsWith(suffix, StringComparison.Ordinal);
    }

    private static string Get(AnalyzerConfigOptions options, string key, string fallback) =>
        options.TryGetValue(key, out var value) ? value : fallback;

    private static ImmutableArray<ImmutableArray<string[]>> ParseLayers(string value) =>
        value.Split('>')
            .Select(rank => rank.Split('|').Select(Segments).Where(s => s.Length > 0).ToImmutableArray())
            .Where(rank => !rank.IsEmpty)
            .ToImmutableArray();

    private static ImmutableArray<string> ParseList(string value, char separator) =>
        value.Split(separator).Select(s => s.Trim()).Where(s => s.Length > 0).ToImmutableArray();

    private static ImmutableArray<KeyValuePair<string, ImmutableArray<string>>> ParseMap(string value, char separator) =>
        value.Split(',')
            .Select(entry => entry.Split(Colon, 2))
            .Where(parts => parts.Length == 2 && parts[0].Trim().Length > 0)
            .Select(parts => new KeyValuePair<string, ImmutableArray<string>>(parts[0].Trim(), ParseList(parts[1], separator)))
            .Where(pair => !pair.Value.IsEmpty)
            .ToImmutableArray();
}

/// <summary>Reads and caches the options of each file once per compilation.</summary>
internal sealed class OptionsCache
{
    private readonly AnalyzerConfigOptionsProvider _provider;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<SyntaxTree, ArchitectureOptions> _byTree = new();

    public OptionsCache(AnalyzerConfigOptionsProvider provider) => _provider = provider;

    public ArchitectureOptions For(SyntaxTree tree) =>
        _byTree.GetOrAdd(tree, t => ArchitectureOptions.From(_provider.GetOptions(t)));
}
