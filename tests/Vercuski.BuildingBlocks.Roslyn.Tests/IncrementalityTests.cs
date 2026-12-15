using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Vercuski.BuildingBlocks.Generators;

namespace Vercuski.BuildingBlocks.Roslyn.Tests;

/// <summary>
/// The generators must not redo work on edits that cannot change their output, or they slow down the IDE on
/// every keystroke. These tests run a generator, edit the compilation, run it again and read the reason each
/// tracked step gives for its output.
/// </summary>
internal sealed class IncrementalityTests
{
    private const string Unrelated = """
        namespace Shop.Api.Other
        {
            public static class Pricing
            {
                public static decimal Total(decimal price, int quantity) => price * quantity;
            }
        }
        """;

    [Test]
    public void Editing_a_method_body_leaves_the_registration_output_cached()
    {
        var reasons = RunTwice(
            new ServiceRegistrationGenerator(),
            ServiceRegistrationGenerator.OutputTrackingName,
            Unrelated.Replace("price * quantity", "price * quantity * 1.0m", StringComparison.Ordinal),
            Sources.FluentValidation, Sources.VerticalSlices, Sources.SliceRegistration);

        Assert.That(reasons, Is.All.EqualTo(IncrementalStepRunReason.Cached).Or.EqualTo(IncrementalStepRunReason.Unchanged));
    }

    [Test]
    public void Editing_a_method_body_leaves_the_dispatch_output_cached()
    {
        var reasons = RunTwice(
            new RequestDispatcherGenerator(),
            RequestDispatcherGenerator.OutputTrackingName,
            Unrelated.Replace("price * quantity", "price * quantity * 1.0m", StringComparison.Ordinal),
            Sources.Onion, Sources.OnionDispatcher);

        Assert.That(reasons, Is.All.EqualTo(IncrementalStepRunReason.Cached).Or.EqualTo(IncrementalStepRunReason.Unchanged));
    }

    [Test]
    public void Adding_a_handler_changes_the_dispatch_output()
    {
        const string NewHandler = """
            using System.Threading;
            using System.Threading.Tasks;
            using Shop.Application.Abstractions;

            namespace Shop.Application.Actions.Orders.Commands
            {
                public sealed record CancelOrderRequest(int Id) : ICommandRequest<bool>;

                internal sealed class CancelOrderHandler(ICommandDbContext db) : ICommandHandler<CancelOrderRequest, bool>
                {
                    public Task<bool> Handle(CancelOrderRequest request, CancellationToken cancellationToken) => Task.FromResult(db is not null);
                }
            }
            """;

        var reasons = RunTwice(
            new RequestDispatcherGenerator(),
            RequestDispatcherGenerator.OutputTrackingName,
            NewHandler,
            Sources.Onion, Sources.OnionDispatcher);

        Assert.That(reasons, Has.Some.EqualTo(IncrementalStepRunReason.Modified));
    }

    /// <summary>
    /// Runs the generator over <paramref name="sources"/> plus <see cref="Unrelated"/>, then again with that
    /// file replaced by <paramref name="edited"/>, and returns the reasons the second run gives for the step.
    /// </summary>
    private static IncrementalStepRunReason[] RunTwice(IIncrementalGenerator generator, string step, string edited, params string[] sources)
    {
        var compilation = Compilations.Create([.. sources, Unrelated]);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [generator.AsSourceGenerator()],
            parseOptions: Compilations.ParseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        driver = driver.RunGenerators(compilation);

        var old = compilation.SyntaxTrees.Last();
        var changed = compilation.ReplaceSyntaxTree(old, CSharpSyntaxTree.ParseText(edited, Compilations.ParseOptions, old.FilePath));
        var result = driver.RunGenerators(changed).GetRunResult().Results.Single();

        return result.TrackedSteps[step]
            .SelectMany(run => run.Outputs)
            .Select(output => output.Reason)
            .ToArray();
    }
}
