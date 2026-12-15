using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Rename;

namespace Vercuski.BuildingBlocks.Analyzers.CodeFixes;

/// <summary>Fixes VBB1006 by renaming the type, and every reference to it, to end with the required suffix.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AddSuffixCodeFix))]
[Shared]
public sealed class AddSuffixCodeFix : CodeFixProvider
{
    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(Rules.RequiredSuffix.Id);

    // Renames touch the whole solution, so they are fixed one at a time.
    /// <inheritdoc />
    public override FixAllProvider? GetFixAllProvider() => null;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        var model = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        if (root?.FindToken(context.Span.Start).Parent?.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().FirstOrDefault() is not { } declaration
            || model?.GetDeclaredSymbol(declaration, context.CancellationToken) is not { } symbol)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue(TypeRulesAnalyzer.SuffixProperty, out var suffix) || string.IsNullOrEmpty(suffix))
            {
                continue;
            }

            var name = symbol.Name + suffix;
            context.RegisterCodeFix(
                CodeAction.Create(
                    $"Rename to '{name}'",
                    cancellationToken => Rename(context.Document.Project.Solution, symbol, name, cancellationToken),
                    equivalenceKey: nameof(AddSuffixCodeFix) + suffix),
                diagnostic);
        }
    }

    private static Task<Solution> Rename(Solution solution, ISymbol symbol, string name, CancellationToken cancellationToken) =>
        Renamer.RenameSymbolAsync(solution, symbol, new SymbolRenameOptions(), name, cancellationToken);
}
