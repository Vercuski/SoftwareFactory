using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;
using Vercuski.BuildingBlocks.Analyzers;

namespace Factory.Mcp;

/// <summary>A VBB diagnostic, as the analyzer or generator that reports it describes it.</summary>
/// <param name="Id">The diagnostic ID, for example VBB1004.</param>
/// <param name="Title">The short title.</param>
/// <param name="MessageFormat">The message, with {0}-style placeholders for the names in each finding.</param>
/// <param name="Description">What the rule checks and why.</param>
/// <param name="Category">The diagnostic category.</param>
/// <param name="DefaultSeverity">Warning or Error.</param>
/// <param name="Source">"analyzer" (Vercuski.BuildingBlocks.Analyzers) or "generator" (Vercuski.BuildingBlocks.Generators).</param>
/// <param name="HelpLink">The documentation link.</param>
/// <param name="HasCodeFix">Whether an IDE code fix exists for it.</param>
public sealed record RuleDescriptor(
    string Id,
    string Title,
    string MessageFormat,
    string Description,
    string Category,
    string DefaultSeverity,
    string Source,
    string HelpLink,
    bool HasCodeFix);

/// <summary>
/// Every VBB diagnostic, read at startup from the analyzer, code fix and generator assemblies this server ships
/// with, so the explanations always match the rules that run in the build.
/// </summary>
public sealed class RuleCatalog
{
    private readonly ImmutableDictionary<string, RuleDescriptor> _rules;

    /// <summary>Loads the rules.</summary>
    public RuleCatalog()
    {
        Assembly analyzers = typeof(Rules).Assembly;
        Assembly codeFixes = typeof(Vercuski.BuildingBlocks.Analyzers.CodeFixes.SealTypeCodeFix).Assembly;
        Assembly generators = typeof(Vercuski.BuildingBlocks.Generators.ServiceRegistrationGenerator).Assembly;

        ImmutableHashSet<string> fixable = [.. Instances<CodeFixProvider>(codeFixes).SelectMany(fix => fix.FixableDiagnosticIds)];

        IEnumerable<(DiagnosticDescriptor Descriptor, string Source)> descriptors =
            Instances<DiagnosticAnalyzer>(analyzers).SelectMany(analyzer => analyzer.SupportedDiagnostics).Select(d => (d, "analyzer"))
            .Concat(StaticDescriptors(generators).Select(d => (d, "generator")));

        _rules = descriptors
            .Where(entry => entry.Descriptor.Id.StartsWith("VBB", StringComparison.Ordinal))
            .GroupBy(entry => entry.Descriptor.Id, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToImmutableDictionary(
                entry => entry.Descriptor.Id,
                entry => new RuleDescriptor(
                    entry.Descriptor.Id,
                    entry.Descriptor.Title.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    entry.Descriptor.MessageFormat.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    entry.Descriptor.Description.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    entry.Descriptor.Category,
                    entry.Descriptor.DefaultSeverity.ToString(),
                    entry.Source,
                    entry.Descriptor.HelpLinkUri,
                    fixable.Contains(entry.Descriptor.Id)),
                StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Gets every rule, ordered by ID.</summary>
    public IReadOnlyList<RuleDescriptor> All => [.. _rules.Values.OrderBy(rule => rule.Id, StringComparer.Ordinal)];

    /// <summary>Returns the rule with <paramref name="id"/>, ignoring case, or null.</summary>
    /// <param name="id">The diagnostic ID.</param>
    /// <returns>The rule, or null.</returns>
    public RuleDescriptor? Find(string id) => _rules.GetValueOrDefault(id.Trim());

    private static IEnumerable<T> Instances<T>(Assembly assembly)
        where T : class =>
        assembly.GetTypes()
            .Where(type => typeof(T).IsAssignableFrom(type) && type is { IsAbstract: false, IsGenericTypeDefinition: false }
                && type.GetConstructor(Type.EmptyTypes) is not null)
            .Select(type => (T)Activator.CreateInstance(type)!);

    // The generators keep their descriptors in static fields rather than behind a public API.
    private static IEnumerable<DiagnosticDescriptor> StaticDescriptors(Assembly assembly) =>
        assembly.GetTypes()
            .SelectMany(type => type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            .Where(field => field.FieldType == typeof(DiagnosticDescriptor))
            .Select(field => (DiagnosticDescriptor)field.GetValue(null)!);
}
