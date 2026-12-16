using System.Collections.Frozen;

namespace Factory.Mcp;

/// <summary>How to fix a VBB finding, and the .editorconfig key that configures the rule.</summary>
/// <param name="Fix">What to change in the code. Never "suppress the warning".</param>
/// <param name="ConfigurationKey">The .editorconfig key that sets the rule up, or null for a generator diagnostic.</param>
public sealed record RuleFix(string Fix, string? ConfigurationKey);

/// <summary>
/// The fix for each VBB rule. The descriptions themselves come from the analyzers (see <see cref="RuleCatalog"/>);
/// a test fails when a rule has no entry here or an entry names a rule that does not exist.
/// </summary>
internal static class RuleGuidance
{
    public static readonly FrozenDictionary<string, RuleFix> Fixes = new Dictionary<string, RuleFix>(StringComparer.OrdinalIgnoreCase)
    {
        ["VBB0001"] = new(
            "Make the [RegisterImplementations] method 'static partial' with no body, in a non-generic partial class, taking one IServiceCollection and returning it or void. The message says which part is wrong.",
            null),
        ["VBB0101"] = new(
            "Make the [GenerateDispatch] method a partial method with no body, one type parameter TResponse, the parameters (IServiceProvider, IRequest<TResponse>, CancellationToken) and the return type Task<TResponse>. Check that the handler and behavior interfaces still have the Handle methods the template defines.",
            null),
        ["VBB0102"] = new(
            "Add exactly one handler for the request (a sealed class named ...Handler implementing the matching handler interface), or delete the request type if nothing sends it.",
            null),
        ["VBB0103"] = new(
            "Keep one handler for the request and response and delete or merge the others. If both are needed, give them different request types.",
            null),
        ["VBB1001"] = new(
            "Move the code so the dependency points inwards: put the shared type in the inner layer (or an abstraction of it there, implemented in the outer layer), and have the outer layer depend on the inner one. Never add a reference from an inner project to an outer one.",
            "vbb_layers"),
        ["VBB1002"] = new(
            "Keep that namespace out of this layer: define a port (interface) in the inner layer and implement it with the library in the outer layer, for example a repository in Persistence or Infrastructure.",
            "vbb_forbidden_namespaces"),
        ["VBB1003"] = new(
            "Do not use one slice's types from another. Duplicate the small piece the slice needs, or move genuinely shared code out of Features (for example into Common, the Domain or Infrastructure).",
            "vbb_slices_namespace"),
        ["VBB1004"] = new(
            "Add 'sealed' to the class. The IDE code fix does it; from the command line, edit the declaration.",
            "vbb_sealed_types"),
        ["VBB1005"] = new(
            "Move the type into the required namespace (for an endpoint or slice handler, under the slice's folder in Features) and update its namespace declaration.",
            "vbb_required_namespaces"),
        ["VBB1006"] = new(
            "Rename the type so it ends with the required suffix (Endpoint, Handler or Validator), and update its references. The IDE code fix renames it everywhere.",
            "vbb_required_suffixes"),
        ["VBB1007"] = new(
            "Take one of the listed ports in the handler's constructor and reach the data through it: a command handler takes a command port (ICommandDbContext, IBulkCommandDbContext or a ...CommandRepository), a query handler a query port (IQueryDbContext or a ...QueryRepository). Do not use a DbContext, connection or command-side port from a query handler.",
            "vbb_handler_ports"),
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
}
