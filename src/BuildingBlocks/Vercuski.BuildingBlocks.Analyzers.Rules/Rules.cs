using Microsoft.CodeAnalysis;
using Vercuski.BuildingBlocks.Roslyn;

namespace Vercuski.BuildingBlocks.Analyzers;

/// <summary>The architecture diagnostics. IDs are stable: a rule that is retired keeps its ID unused.</summary>
public static class Rules
{
    private const string Architecture = "Architecture";
    private const string Naming = "Naming";

    /// <summary>VBB1001: a layer depends on an outer layer, or on a peer it must stay independent of.</summary>
    public static readonly DiagnosticDescriptor LayerDependency = Create(
        "VBB1001",
        "Layer depends on an outer layer",
        "'{0}' is in layer '{1}' and must not depend on '{2}' in layer '{3}'",
        Architecture,
        "Each layer may depend only on the layers listed before it in vbb_layers, so that dependencies point inwards.");

    /// <summary>VBB1002: a layer uses a namespace that it is configured to stay clear of.</summary>
    public static readonly DiagnosticDescriptor ForbiddenNamespace = Create(
        "VBB1002",
        "Layer uses a forbidden namespace",
        "'{0}' is in layer '{1}' and must not use '{2}' from '{3}'",
        Architecture,
        "vbb_forbidden_namespaces lists namespaces, such as a data access library, that a layer must not use.");

    /// <summary>VBB1003: a vertical slice references another slice.</summary>
    public static readonly DiagnosticDescriptor SliceReference = Create(
        "VBB1003",
        "Slice references another slice",
        "Slice '{0}' must not reference '{1}' from slice '{2}'",
        Architecture,
        "Each folder under the slices namespace (vbb_slices_namespace, Features by default) is a vertical slice and must stay independent of the others; shared code belongs outside the slices.");

    /// <summary>VBB1004: a type that implements a configured type is not sealed.</summary>
    public static readonly DiagnosticDescriptor MustBeSealed = Create(
        "VBB1004",
        "Type must be sealed",
        "'{0}' implements '{1}' and must be sealed",
        Architecture,
        "Concrete implementations of the types in vbb_sealed_types must be sealed.");

    /// <summary>VBB1005: a type that implements a configured type is outside its namespace.</summary>
    public static readonly DiagnosticDescriptor RequiredNamespace = Create(
        "VBB1005",
        "Type is outside its required namespace",
        "'{0}' implements '{1}' and must be in a '{2}' namespace",
        Architecture,
        "vbb_required_namespaces says which namespace the implementations of a type must live in.");

    /// <summary>VBB1006: a type that implements a configured type lacks the name suffix.</summary>
    public static readonly DiagnosticDescriptor RequiredSuffix = Create(
        "VBB1006",
        "Type name lacks its required suffix",
        "'{0}' implements '{1}' and its name must end with '{2}'",
        Naming,
        "vbb_required_suffixes says how the implementations of a type must be named.");

    /// <summary>VBB1007: a handler does not take any of its ports in a constructor.</summary>
    public static readonly DiagnosticDescriptor HandlerPort = Create(
        "VBB1007",
        "Handler does not depend on a port",
        "'{0}' implements '{1}' and must take one of these ports in its constructor: {2}",
        Architecture,
        "vbb_handler_ports lists the abstractions (ports) a handler must depend on, so that it reaches data through them rather than directly.");

    private static DiagnosticDescriptor Create(string id, string title, string message, string category, string description) =>
        new(id, title, message, category, DiagnosticSeverity.Warning, isEnabledByDefault: true, description, HelpLinks.For(id));
}
