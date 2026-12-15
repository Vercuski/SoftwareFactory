using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Vercuski.BuildingBlocks.Roslyn;

namespace Vercuski.BuildingBlocks.Generators;

/// <summary>
/// Finds the concrete types declared in the compilation and what they implement: the compile-time version of
/// scanning an assembly with reflection. Each type is reduced to strings, so an edit that does not change a
/// type's declaration leaves its model equal and the steps after it cached.
/// </summary>
internal static class TypeScanner
{
    public const string TrackingName = "Vercuski.Candidates";

    public static readonly SymbolDisplayFormat FullyQualified = SymbolDisplayFormat.FullyQualifiedFormat
        .WithMiscellaneousOptions(SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static readonly SymbolDisplayFormat DefinitionFormat = SymbolDisplayFormat.FullyQualifiedFormat;

    public static IncrementalValueProvider<ImmutableArray<TypeCandidate>> Candidates(IncrementalGeneratorInitializationContext context) =>
        context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is TypeDeclarationSyntax { BaseList: not null }
                    and (ClassDeclarationSyntax or RecordDeclarationSyntax or StructDeclarationSyntax),
                static (syntax, cancellationToken) => ToCandidate(syntax, cancellationToken))
            .Where(static candidate => candidate is not null)
            .Select(static (candidate, _) => candidate!)
            .WithTrackingName(TrackingName)
            .Collect()
            .Select(static (candidates, _) => Distinct(candidates));

    /// <summary>The key a configured service type is matched by: its generic definition, fully qualified.</summary>
    public static string DefinitionKey(ITypeSymbol type) => type.OriginalDefinition.ToDisplayString(DefinitionFormat);

    private static TypeCandidate? ToCandidate(GeneratorSyntaxContext syntax, CancellationToken cancellationToken)
    {
        if (syntax.SemanticModel.GetDeclaredSymbol(syntax.Node, cancellationToken) is not INamedTypeSymbol type
            || type.IsAbstract
            || type.IsStatic
            || type.IsGenericType
            || !IsAccessible(type))
        {
            return null;
        }

        var implements = new List<ImplementedType>();
        var depth = 0;
        for (var baseType = type.BaseType; baseType is not null && baseType.SpecialType != SpecialType.System_Object; baseType = baseType.BaseType)
        {
            depth++;
            if (baseType.SpecialType == SpecialType.System_ValueType)
            {
                break;
            }

            implements.Add(ToImplemented(baseType));
        }

        implements.AddRange(type.AllInterfaces.Select(ToImplemented));

        return new TypeCandidate(
            type.ToDisplayString(FullyQualified),
            type.TypeKind == TypeKind.Class,
            depth,
            LocationInfo.From(type.Locations.FirstOrDefault()),
            new EquatableArray<ImplementedType>(implements.OrderBy(i => i.FullName, System.StringComparer.Ordinal)));
    }

    private static ImplementedType ToImplemented(INamedTypeSymbol type) => new(
        DefinitionKey(type),
        type.ToDisplayString(FullyQualified),
        new EquatableArray<string>(type.TypeArguments.Select(argument => argument.ToDisplayString(FullyQualified))));

    private static bool IsAccessible(INamedTypeSymbol type)
    {
        for (ISymbol? current = type; current is INamedTypeSymbol named; current = named.ContainingType)
        {
            if (named.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
            {
                return false;
            }

            if (named.IsGenericType)
            {
                return false;
            }
        }

        return true;
    }

    // A partial type declared in several parts with base lists shows up once per part.
    private static ImmutableArray<TypeCandidate> Distinct(ImmutableArray<TypeCandidate> candidates)
    {
        var seen = new HashSet<string>(System.StringComparer.Ordinal);
        var builder = ImmutableArray.CreateBuilder<TypeCandidate>(candidates.Length);
        foreach (var candidate in candidates.OrderBy(c => c.FullName, System.StringComparer.Ordinal))
        {
            if (seen.Add(candidate.FullName))
            {
                builder.Add(candidate);
            }
        }

        return builder.ToImmutable();
    }
}
