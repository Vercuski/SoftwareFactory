using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Vercuski.BuildingBlocks.Analyzers;

/// <summary>
/// Checks the classes that implement configured types: sealed (VBB1004), in the right namespace (VBB1005),
/// named with the right suffix (VBB1006) and, for handlers, depending on a port (VBB1007).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TypeRulesAnalyzer : DiagnosticAnalyzer
{
    /// <summary>The property that carries the required suffix to the code fix.</summary>
    public const string SuffixProperty = "Suffix";

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rules.MustBeSealed, Rules.RequiredNamespace, Rules.RequiredSuffix, Rules.HandlerPort);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var cache = new OptionsCache(start.Options.AnalyzerConfigOptionsProvider);
            start.RegisterSymbolAction(symbol => Analyze(symbol, cache), SymbolKind.NamedType);
        });
    }

    private static void Analyze(SymbolAnalysisContext context, OptionsCache cache)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (type.TypeKind != TypeKind.Class || type.IsStatic || type.IsImplicitlyDeclared)
        {
            return;
        }

        var location = type.Locations.FirstOrDefault(l => l.IsInSource);
        if (location?.SourceTree is null)
        {
            return;
        }

        var options = cache.For(location.SourceTree);
        var implemented = Implemented(type);

        if (!type.IsAbstract && !type.IsSealed && First(options.SealedTypes, implemented) is { } sealedType)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.MustBeSealed, location, type.Name, sealedType));
        }

        if (type.IsAbstract)
        {
            return;
        }

        var ns = ArchitectureOptions.Segments(type.ContainingNamespace?.ToDisplayString());
        foreach (var entry in options.RequiredNamespaces.Where(e => implemented.Contains(e.Key)))
        {
            if (!entry.Value.Any(required => ArchitectureOptions.IndexOf(ns, ArchitectureOptions.Segments(required)) >= 0))
            {
                context.ReportDiagnostic(Diagnostic.Create(Rules.RequiredNamespace, location, type.Name, entry.Key, string.Join("' or '", entry.Value)));
            }
        }

        foreach (var entry in options.RequiredSuffixes.Where(e => implemented.Contains(e.Key)))
        {
            if (!entry.Value.Any(suffix => type.Name.EndsWith(suffix, System.StringComparison.Ordinal)))
            {
                var properties = ImmutableDictionary<string, string?>.Empty.Add(SuffixProperty, entry.Value[0]);
                context.ReportDiagnostic(Diagnostic.Create(Rules.RequiredSuffix, location, properties, type.Name, entry.Key, entry.Value[0]));
            }
        }

        foreach (var entry in options.HandlerPorts.Where(e => implemented.Contains(e.Key)))
        {
            var parameters = type.InstanceConstructors.SelectMany(c => c.Parameters).Select(p => p.Type);
            if (!parameters.Any(parameter => IsPort(parameter, entry.Value)))
            {
                context.ReportDiagnostic(Diagnostic.Create(Rules.HandlerPort, location, type.Name, entry.Key, string.Join(", ", entry.Value)));
            }
        }
    }

    private static bool IsPort(ITypeSymbol parameter, ImmutableArray<string> ports)
    {
        // A port may be wrapped, as in Lazy<IQueryDbContext> or IEnumerable<IQueryRepository>.
        if (ports.Any(port => ArchitectureOptions.Matches(parameter.Name, port)))
        {
            return true;
        }

        return parameter is INamedTypeSymbol { IsGenericType: true } generic
            && generic.TypeArguments.Any(argument => IsPort(argument, ports));
    }

    /// <summary>The simple names of the base classes and interfaces a type implements.</summary>
    private static HashSet<string> Implemented(INamedTypeSymbol type)
    {
        var names = new HashSet<string>(System.StringComparer.Ordinal);
        for (var current = type.BaseType; current is not null && current.SpecialType != SpecialType.System_Object; current = current.BaseType)
        {
            names.Add(current.Name);
        }

        foreach (var @interface in type.AllInterfaces)
        {
            names.Add(@interface.Name);
        }

        return names;
    }

    private static string? First(ImmutableArray<string> names, HashSet<string> implemented) =>
        names.FirstOrDefault(implemented.Contains);
}
