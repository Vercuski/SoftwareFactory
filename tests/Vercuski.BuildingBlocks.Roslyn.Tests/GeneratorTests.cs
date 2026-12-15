using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Vercuski.BuildingBlocks.Generators;

namespace Vercuski.BuildingBlocks.Roslyn.Tests;

internal sealed class GeneratorTests
{
    [Test]
    public void Registration_replaces_the_slice_assembly_scan() =>
        Snapshots.Match(Run(Sources.FluentValidation, Sources.VerticalSlices, Sources.SliceRegistration), "SliceRegistration");

    [Test]
    public void Dispatch_replaces_the_reflection_based_sender() =>
        Snapshots.Match(Run(Sources.Onion, Sources.OnionDispatcher), "OnionDispatch");

    [Test]
    public void Without_an_opt_in_only_the_attributes_are_generated()
    {
        var result = Run(Sources.FluentValidation, Sources.VerticalSlices, Sources.Onion).GetRunResult();

        Assert.That(
            result.GeneratedTrees.Select(tree => Path.GetFileName(tree.FilePath)),
            Is.EquivalentTo(new[]
            {
                "Microsoft.CodeAnalysis.EmbeddedAttribute.cs",
                "Microsoft.CodeAnalysis.EmbeddedAttribute.cs",
                "Vercuski.BuildingBlocks.Generators.RegisterImplementationsAttribute.g.cs",
                "Vercuski.BuildingBlocks.Generators.GenerateDispatchAttribute.g.cs",
            }));
    }

    [Test]
    public void Generated_code_compiles_without_warnings()
    {
        Run(out var output, Sources.FluentValidation, Sources.VerticalSlices, Sources.SliceRegistration, Sources.Onion, Sources.OnionDispatcher);

        var problems = output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning);

        Assert.That(problems, Is.Empty);
    }

    [Test]
    public void Invalid_registration_method_is_reported()
    {
        const string Source = """
            using Microsoft.Extensions.DependencyInjection;
            using Vercuski.BuildingBlocks.Generators;

            public partial class Registrations
            {
                [RegisterImplementations(typeof(System.IDisposable))]
                public partial IServiceCollection AddAll(IServiceCollection services);
            }
            """;

        var diagnostics = Run(Source).GetRunResult().Diagnostics;

        Assert.That(diagnostics.Select(d => (d.Id, d.GetMessage(System.Globalization.CultureInfo.InvariantCulture))), Is.EqualTo(new[]
        {
            ("VBB0001", "'AddAll' cannot be generated: it must be static"),
        }));
    }

    [Test]
    public void Invalid_dispatch_method_is_reported()
    {
        const string Source = """
            using System.Threading.Tasks;
            using Vercuski.BuildingBlocks.Generators;

            public partial class Sender
            {
                [GenerateDispatch(typeof(System.IDisposable))]
                private static partial Task<object> Dispatch(object request);
            }
            """;

        var diagnostics = Run(Source).GetRunResult().Diagnostics;

        Assert.That(diagnostics.Select(d => d.Id), Is.EqualTo(new[] { "VBB0101" }));
    }

    [Test]
    public void Requests_without_a_handler_or_with_two_are_reported()
    {
        const string Extra = """
            using System.Threading;
            using System.Threading.Tasks;
            using Shop.Application.Abstractions;

            namespace Shop.Application.Actions.Orders.Commands
            {
                public sealed record CancelOrderRequest(int Id) : ICommandRequest<bool>;

                internal sealed class SecondCreateOrderHandler(ICommandDbContext db) : ICommandHandler<CreateOrderRequest, int>
                {
                    public Task<int> Handle(CreateOrderRequest request, CancellationToken cancellationToken) => Task.FromResult(db is null ? 0 : 2);
                }
            }
            """;

        var diagnostics = Run(Sources.Onion, Sources.OnionDispatcher, Extra).GetRunResult().Diagnostics;

        Assert.That(diagnostics.Select(d => d.Id).Order(), Is.EqualTo(new[] { "VBB0102", "VBB0103", "VBB0103" }));
    }

    internal static GeneratorDriver Run(params string[] sources) => Run(out _, sources);

    internal static GeneratorDriver Run(out Compilation output, params string[] sources)
    {
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new ServiceRegistrationGenerator().AsSourceGenerator(), new RequestDispatcherGenerator().AsSourceGenerator()],
            parseOptions: Compilations.ParseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

        return driver.RunGeneratorsAndUpdateCompilation(Compilations.Create(sources), out output, out _);
    }
}
