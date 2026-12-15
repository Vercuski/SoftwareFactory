using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Vercuski.BuildingBlocks.Analyzers;

/// <summary>
/// Checks every type the code names, and every member it uses, against the dependency rules: layer direction
/// (VBB1001), forbidden namespaces (VBB1002) and slice isolation (VBB1003). These are the rules the template
/// architecture tests check against compiled assemblies, moved to the moment the code is typed.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ReferenceAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rules.LayerDependency, Rules.ForbiddenNamespace, Rules.SliceReference);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var cache = new OptionsCache(start.Options.AnalyzerConfigOptionsProvider);
            start.RegisterSyntaxNodeAction(
                node => Analyze(node, cache),
                SyntaxKind.IdentifierName,
                SyntaxKind.GenericName);
        });
    }

    private static void Analyze(SyntaxNodeAnalysisContext context, OptionsCache cache)
    {
        var node = (SimpleNameSyntax)context.Node;
        if (node.Ancestors().Any(a => a is UsingDirectiveSyntax
            || (a is BaseNamespaceDeclarationSyntax declaration && declaration.Name.Span.Contains(node.Span))))
        {
            return;
        }

        var referenced = ReferencedType(context.SemanticModel, node, context.CancellationToken);
        if (referenced is null)
        {
            return;
        }

        var from = context.ContainingSymbol as INamedTypeSymbol ?? context.ContainingSymbol?.ContainingType;
        if (from is null || SymbolEqualityComparer.Default.Equals(from, referenced) || IsNestedIn(from, referenced) || IsNestedIn(referenced, from))
        {
            return;
        }

        var fromNamespace = Namespace(from);
        var toNamespace = Namespace(referenced);
        if (fromNamespace == toNamespace)
        {
            return;
        }

        var options = cache.For(node.SyntaxTree);
        var fromSegments = ArchitectureOptions.Segments(fromNamespace);
        var toSegments = ArchitectureOptions.Segments(toNamespace);
        var location = node.GetLocation();
        var fromName = from.ToDisplayString();
        var toName = referenced.ToDisplayString();

        CheckLayers(context, options, fromSegments, toSegments, location, fromName, toName);
        CheckForbidden(context, options, fromSegments, toNamespace, location, fromName, toName);
        CheckSlices(context, options, fromSegments, toSegments, location, toName);
    }

    private static void CheckLayers(
        SyntaxNodeAnalysisContext context, ArchitectureOptions options, string[] from, string[] to, Location location, string fromName, string toName)
    {
        var fromLayer = Layer(options, from);
        var toLayer = Layer(options, to);
        if (fromLayer.Rank < 0 || toLayer.Rank < 0 || fromLayer.Name == toLayer.Name)
        {
            return;
        }

        // Inner ranks come first; a rank may use the ranks before it, but not its peers or the ranks after it.
        if (toLayer.Rank >= fromLayer.Rank)
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.LayerDependency, location, fromName, fromLayer.Name, toName, toLayer.Name));
        }
    }

    private static void CheckForbidden(
        SyntaxNodeAnalysisContext context, ArchitectureOptions options, string[] from, string toNamespace, Location location, string fromName, string toName)
    {
        foreach (var entry in options.ForbiddenNamespaces)
        {
            if (ArchitectureOptions.IndexOf(from, ArchitectureOptions.Segments(entry.Key)) < 0)
            {
                continue;
            }

            foreach (var forbidden in entry.Value)
            {
                if (toNamespace == forbidden || toNamespace.StartsWith(forbidden + ".", StringComparison.Ordinal))
                {
                    context.ReportDiagnostic(Diagnostic.Create(Rules.ForbiddenNamespace, location, fromName, entry.Key, toName, forbidden));
                    return;
                }
            }
        }
    }

    private static void CheckSlices(
        SyntaxNodeAnalysisContext context, ArchitectureOptions options, string[] from, string[] to, Location location, string toName)
    {
        var at = ArchitectureOptions.IndexOf(from, options.SlicesNamespace);
        var slice = at + options.SlicesNamespace.Length;
        if (at < 0 || slice >= from.Length || slice >= to.Length)
        {
            return;
        }

        // Both must be under the same slices namespace, in different slices.
        for (var i = 0; i < slice; i++)
        {
            if (!string.Equals(from[i], to[i], StringComparison.Ordinal))
            {
                return;
            }
        }

        if (!string.Equals(from[slice], to[slice], StringComparison.Ordinal))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rules.SliceReference, location, from[slice], toName, to[slice]));
        }
    }

    private static (int Rank, string Name) Layer(ArchitectureOptions options, string[] segments)
    {
        var best = (Rank: -1, Name: string.Empty, Index: int.MaxValue, Length: 0);
        for (var rank = 0; rank < options.Layers.Length; rank++)
        {
            foreach (var layer in options.Layers[rank])
            {
                var index = ArchitectureOptions.IndexOf(segments, layer);
                if (index >= 0 && (index < best.Index || (index == best.Index && layer.Length > best.Length)))
                {
                    best = (rank, string.Join(".", layer), index, layer.Length);
                }
            }
        }

        return (best.Rank, best.Name);
    }

    private static INamedTypeSymbol? ReferencedType(SemanticModel model, SimpleNameSyntax node, System.Threading.CancellationToken cancellationToken)
    {
        // Type.Member and Type.Nested are reported once, at the type name on the left.
        var left = node.Parent switch
        {
            MemberAccessExpressionSyntax access when access.Name == node => access.Expression,
            QualifiedNameSyntax qualified when qualified.Right == node => qualified.Left,
            _ => null,
        };
        if (left is not null && model.GetSymbolInfo(left, cancellationToken).Symbol is INamedTypeSymbol)
        {
            return null;
        }

        var info = model.GetSymbolInfo(node, cancellationToken);
        var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        switch (symbol)
        {
            case INamedTypeSymbol type:
                return type.OriginalDefinition;
            case IMethodSymbol { MethodKind: MethodKind.Constructor } constructor:
                return constructor.ContainingType.OriginalDefinition;
            case IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol:
                var containing = symbol is IMethodSymbol { ReducedFrom: { } reduced } ? reduced.ContainingType : symbol.ContainingType;
                return containing?.OriginalDefinition;
            default:
                return null;
        }
    }

    private static bool IsNestedIn(INamedTypeSymbol type, INamedTypeSymbol outer)
    {
        for (var current = type.ContainingType; current is not null; current = current.ContainingType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, outer.OriginalDefinition))
            {
                return true;
            }
        }

        return false;
    }

    private static string Namespace(ISymbol symbol) =>
        symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : string.Empty;
}
