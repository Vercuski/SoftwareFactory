using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Vercuski.BuildingBlocks.Roslyn;

namespace Vercuski.BuildingBlocks.Generators;

/// <summary>Where a diagnostic goes, kept as values so that models stay equatable.</summary>
internal sealed record LocationInfo(string FilePath, TextSpan Span, LinePositionSpan LineSpan)
{
    public static LocationInfo? From(Location? location) =>
        location is null || location.SourceTree is null
            ? null
            : new LocationInfo(location.SourceTree.FilePath, location.SourceSpan, location.GetLineSpan().Span);

    public Location ToLocation() => Location.Create(FilePath, Span, LineSpan);
}

/// <summary>A diagnostic to report from the output step.</summary>
internal sealed record DiagnosticInfo(string Id, LocationInfo? Location, EquatableArray<string> Arguments)
{
    public Diagnostic ToDiagnostic()
    {
        var descriptor = Descriptors.ById(Id);
        var args = new object[Arguments.Length];
        for (var i = 0; i < args.Length; i++)
        {
            args[i] = Arguments[i];
        }

        return Diagnostic.Create(descriptor, Location?.ToLocation(), args);
    }
}

/// <summary>A type that encloses the partial method, from the outside in.</summary>
internal sealed record ContainingType(string Keyword, string Name, bool IsStatic);

/// <summary>The partial method that the generator implements.</summary>
internal sealed record PartialMethod(
    string Namespace,
    EquatableArray<ContainingType> ContainingTypes,
    string Modifiers,
    string ReturnType,
    string Name,
    string TypeParameters,
    string Parameters,
    EquatableArray<string> ParameterNames);

/// <summary>A generated file and the diagnostics to report with it.</summary>
internal sealed record GeneratedFile(string? HintName, string? Source, DiagnosticInfo? Diagnostic, EquatableArray<DiagnosticInfo> MoreDiagnostics = default)
{
    public void Emit(SourceProductionContext context)
    {
        if (Diagnostic is not null)
        {
            context.ReportDiagnostic(Diagnostic.ToDiagnostic());
        }

        foreach (var diagnostic in MoreDiagnostics)
        {
            context.ReportDiagnostic(diagnostic.ToDiagnostic());
        }

        if (HintName is not null && Source is not null)
        {
            context.AddSource(HintName, Source);
        }
    }
}

/// <summary>A base type or interface that a candidate type implements.</summary>
/// <param name="DefinitionKey">The generic definition, fully qualified, used to match a configured service type.</param>
/// <param name="FullName">The type as implemented, fully qualified.</param>
/// <param name="TypeArguments">Its type arguments, fully qualified.</param>
internal sealed record ImplementedType(string DefinitionKey, string FullName, EquatableArray<string> TypeArguments);

/// <summary>A concrete, non-generic type in the compilation that implements something.</summary>
internal sealed record TypeCandidate(
    string FullName,
    bool IsClass,
    int Depth,
    LocationInfo? Location,
    EquatableArray<ImplementedType> Implements);
