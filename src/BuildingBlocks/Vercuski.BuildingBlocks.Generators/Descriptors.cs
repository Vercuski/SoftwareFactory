using System;
using Microsoft.CodeAnalysis;
using Vercuski.BuildingBlocks.Roslyn;

namespace Vercuski.BuildingBlocks.Generators;

/// <summary>The diagnostics the generators report.</summary>
internal static class Descriptors
{
    private const string Category = "Usage";

    public static readonly DiagnosticDescriptor InvalidRegistrationMethod = new(
        "VBB0001",
        "Invalid registration method",
        "'{0}' cannot be generated: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A method marked [RegisterImplementations] must be a static partial method without a body, in a non-generic partial type, taking one IServiceCollection and returning it or void.",
        helpLinkUri: HelpLinks.For("VBB0001"));

    public static readonly DiagnosticDescriptor InvalidDispatchMethod = new(
        "VBB0101",
        "Invalid dispatch method",
        "'{0}' cannot be generated: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A method marked [GenerateDispatch] must be a partial method without a body with one type parameter TResponse, taking (IServiceProvider, IRequest<TResponse>, CancellationToken) and returning Task<TResponse>, and the handler and behavior interfaces must have the expected Handle methods.",
        helpLinkUri: HelpLinks.For("VBB0101"));

    public static readonly DiagnosticDescriptor RequestWithoutHandler = new(
        "VBB0102",
        "Request has no handler",
        "Request '{0}' has no handler implementing '{1}', so sending it throws",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "Every request type in the assembly should have exactly one handler, or sending it fails at run time.",
        helpLinkUri: HelpLinks.For("VBB0102"));

    public static readonly DiagnosticDescriptor RequestWithManyHandlers = new(
        "VBB0103",
        "Request has more than one handler",
        "Request '{0}' has more than one handler: {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A request is sent to exactly one handler, so two handlers for the same request and response are ambiguous.",
        helpLinkUri: HelpLinks.For("VBB0103"));

    public static DiagnosticDescriptor ById(string id) => id switch
    {
        "VBB0001" => InvalidRegistrationMethod,
        "VBB0101" => InvalidDispatchMethod,
        "VBB0102" => RequestWithoutHandler,
        "VBB0103" => RequestWithManyHandlers,
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown diagnostic."),
    };
}
