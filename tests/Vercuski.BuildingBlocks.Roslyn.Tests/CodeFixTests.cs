using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Testing;
using Vercuski.BuildingBlocks.Analyzers;
using Vercuski.BuildingBlocks.Analyzers.CodeFixes;

namespace Vercuski.BuildingBlocks.Roslyn.Tests;

internal sealed class CodeFixTests
{
    private const string Ports = """
        namespace Shop.Application.Abstractions
        {
            public interface IRequestHandler<in TRequest, TResponse> { }
        }
        """;

    [Test]
    public Task Seal_fix_adds_sealed_after_the_access_modifier() =>
        Fix<SealTypeCodeFix>(
            Ports + """

            namespace Shop.Application
            {
                internal class {|#0:OrderHandler|} : Abstractions.IRequestHandler<int, int> { }
            }
            """,
            Ports + """

            namespace Shop.Application
            {
                internal sealed class OrderHandler : Abstractions.IRequestHandler<int, int> { }
            }
            """,
            new DiagnosticResult(Rules.MustBeSealed).WithLocation(0).WithArguments("OrderHandler", "IRequestHandler"));

    [Test]
    public Task Seal_fix_keeps_partial_last() =>
        Fix<SealTypeCodeFix>(
            Ports + """

            namespace Shop.Application
            {
                public partial class {|#0:OrderHandler|} : Abstractions.IRequestHandler<int, int> { }
            }
            """,
            Ports + """

            namespace Shop.Application
            {
                public sealed partial class OrderHandler : Abstractions.IRequestHandler<int, int> { }
            }
            """,
            new DiagnosticResult(Rules.MustBeSealed).WithLocation(0).WithArguments("OrderHandler", "IRequestHandler"));

    [Test]
    public Task Seal_fix_works_without_modifiers() =>
        Fix<SealTypeCodeFix>(
            Ports + """

            namespace Shop.Application
            {
                class {|#0:OrderHandler|} : Abstractions.IRequestHandler<int, int> { }
            }
            """,
            Ports + """

            namespace Shop.Application
            {
                sealed class OrderHandler : Abstractions.IRequestHandler<int, int> { }
            }
            """,
            new DiagnosticResult(Rules.MustBeSealed).WithLocation(0).WithArguments("OrderHandler", "IRequestHandler"));

    [Test]
    public Task Suffix_fix_renames_the_type_and_its_references() =>
        Fix<AddSuffixCodeFix>(
            Ports + """

            namespace Shop.Application
            {
                internal sealed class {|#0:CreateOrder|} : Abstractions.IRequestHandler<int, int>
                {
                    public static CreateOrder Make() => new CreateOrder();
                }
            }
            """,
            Ports + """

            namespace Shop.Application
            {
                internal sealed class CreateOrderHandler : Abstractions.IRequestHandler<int, int>
                {
                    public static CreateOrderHandler Make() => new CreateOrderHandler();
                }
            }
            """,
            new DiagnosticResult(Rules.RequiredSuffix).WithLocation(0).WithArguments("CreateOrder", "IRequestHandler", "Handler"));

    private static Task Fix<TCodeFix>(string source, string fixedSource, DiagnosticResult expected)
        where TCodeFix : CodeFixProvider, new()
    {
        var test = new CSharpCodeFixTest<TypeRulesAnalyzer, TCodeFix, DefaultVerifier>
        {
            ReferenceAssemblies = Compilations.RuntimeReferences,
            TestCode = source,
            FixedCode = fixedSource,
        };
        test.TestState.AdditionalReferences.AddRange(Compilations.References);
        test.FixedState.AdditionalReferences.AddRange(Compilations.References);
        test.ExpectedDiagnostics.Add(expected);
        return test.RunAsync();
    }
}
