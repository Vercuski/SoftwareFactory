using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Vercuski.BuildingBlocks.Analyzers.CodeFixes;

/// <summary>Fixes VBB1004 by adding the <c>sealed</c> modifier.</summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(SealTypeCodeFix))]
[Shared]
public sealed class SealTypeCodeFix : CodeFixProvider
{
    /// <inheritdoc />
    public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create(Rules.MustBeSealed.Id);

    /// <inheritdoc />
    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    /// <inheritdoc />
    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (root?.FindToken(context.Span.Start).Parent?.AncestorsAndSelf().OfType<ClassDeclarationSyntax>().FirstOrDefault() is not { } declaration)
        {
            return;
        }

        foreach (var diagnostic in context.Diagnostics)
        {
            context.RegisterCodeFix(
                CodeAction.Create(
                    $"Seal '{declaration.Identifier.ValueText}'",
                    _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(declaration, Seal(declaration)))),
                    equivalenceKey: nameof(SealTypeCodeFix)),
                diagnostic);
        }
    }

    // C# orders modifiers as: access, then static/abstract/sealed..., then partial last.
    private static ClassDeclarationSyntax Seal(ClassDeclarationSyntax declaration)
    {
        var modifiers = declaration.Modifiers;
        var sealedToken = SyntaxFactory.Token(SyntaxKind.SealedKeyword).WithTrailingTrivia(SyntaxFactory.Space);
        var partial = modifiers.IndexOf(SyntaxKind.PartialKeyword);
        if (modifiers.Count == 0)
        {
            return declaration
                .WithModifiers(SyntaxFactory.TokenList(sealedToken.WithLeadingTrivia(declaration.Keyword.LeadingTrivia)))
                .WithKeyword(declaration.Keyword.WithLeadingTrivia());
        }

        if (partial == 0)
        {
            var first = modifiers[0];
            return declaration.WithModifiers(modifiers
                .Replace(first, first.WithLeadingTrivia())
                .Insert(0, sealedToken.WithLeadingTrivia(first.LeadingTrivia)));
        }

        return declaration.WithModifiers(partial > 0 ? modifiers.Insert(partial, sealedToken) : modifiers.Add(sealedToken));
    }
}
