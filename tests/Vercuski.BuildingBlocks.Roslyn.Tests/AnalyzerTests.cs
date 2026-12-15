using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using Vercuski.BuildingBlocks.Analyzers;

namespace Vercuski.BuildingBlocks.Roslyn.Tests;

internal sealed class AnalyzerTests
{
    private const string OnionConfig = """
        root = true

        [*.cs]
        vbb_layers = Domain | Infrastructure > Application > Persistence > Presentation
        vbb_forbidden_namespaces = Application: Dapper | Microsoft.EntityFrameworkCore, Presentation.Controllers: Dapper
        """;

    private const string VerticalSliceConfig = """
        root = true

        [*.cs]
        vbb_layers = Domain > Infrastructure > Presentation
        vbb_forbidden_namespaces = Domain: Microsoft.EntityFrameworkCore | Dapper | Microsoft.AspNetCore
        """;

    /// <summary>Separates the files of one test source.</summary>
    private const string NextFile = "\n//--next file--\n";

    private const string Libraries = """
        namespace Dapper { public static class SqlMapper { public static int Execute(this object connection, string sql) => 0; } }
        namespace Microsoft.EntityFrameworkCore { public class DbContext { } }
        """;

    [Test]
    public Task Inner_layer_depending_on_an_outer_layer_is_reported() =>
        Analyze<ReferenceAnalyzer>(OnionConfig, """
            namespace Shop.Persistence { public sealed class OrderStore { } }
            namespace Shop.Domain.Entities
            {
                public sealed class Order
                {
                    public Shop.Persistence.{|#0:OrderStore|}? Store { get; set; }
                }
            }
            """,
            Expect(Rules.LayerDependency, 0, "Shop.Domain.Entities.Order", "Domain", "Shop.Persistence.OrderStore", "Persistence"));

    [Test]
    public Task Peer_layers_must_not_depend_on_each_other() =>
        Analyze<ReferenceAnalyzer>(OnionConfig, """
            namespace Shop.Domain { public sealed class Order { } }
            namespace Shop.Infrastructure
            {
                public static class Clock
                {
                    public static object Make() => new Shop.Domain.{|#0:Order|}();
                }
            }
            """,
            Expect(Rules.LayerDependency, 0, "Shop.Infrastructure.Clock", "Infrastructure", "Shop.Domain.Order", "Domain"));

    [Test]
    public Task Outer_layer_depending_on_an_inner_layer_is_allowed() =>
        Analyze<ReferenceAnalyzer>(OnionConfig, """
            namespace Shop.Domain { public sealed class Order { } }
            namespace Shop.Application { public sealed class OrderService { public Shop.Domain.Order? Order { get; set; } } }
            namespace Shop.Presentation { public sealed class OrderController { public Shop.Application.OrderService? Service { get; set; } } }
            """);

    [Test]
    public Task Layer_using_a_forbidden_namespace_is_reported() =>
        Analyze<ReferenceAnalyzer>(OnionConfig, Libraries + NextFile + """
            using Dapper;

            namespace Shop.Application
            {
                public sealed class Orders
                {
                    public int Run(object connection) => Dapper.{|#0:SqlMapper|}.Execute(connection, "select 1");

                    public int RunExtension(object connection) => connection.{|#1:Execute|}("select 1");
                }
            }
            namespace Shop.Presentation.Controllers
            {
                public sealed class OrdersController : Microsoft.EntityFrameworkCore.DbContext { }
            }
            """,
            Expect(Rules.ForbiddenNamespace, 0, "Shop.Application.Orders", "Application", "Dapper.SqlMapper", "Dapper"),
            Expect(Rules.ForbiddenNamespace, 1, "Shop.Application.Orders", "Application", "Dapper.SqlMapper", "Dapper"));

    [Test]
    public Task Domain_using_a_web_or_data_namespace_is_reported_in_the_vertical_slice_shape() =>
        Analyze<ReferenceAnalyzer>(VerticalSliceConfig, Libraries + NextFile + """
            namespace Shop.Domain
            {
                public sealed class Store : Microsoft.EntityFrameworkCore.{|#0:DbContext|} { }
            }
            """,
            Expect(Rules.ForbiddenNamespace, 0, "Shop.Domain.Store", "Domain", "Microsoft.EntityFrameworkCore.DbContext", "Microsoft.EntityFrameworkCore"));

    [Test]
    public Task Slice_referencing_another_slice_is_reported() =>
        Analyze<ReferenceAnalyzer>(VerticalSliceConfig, """
            namespace Shop.Presentation.Api.Common { public sealed class Problems { } }
            namespace Shop.Presentation.Api.Features.Customers { public static class GetCustomer { public sealed record Query(int Id); } }
            namespace Shop.Presentation.Api.Features.Orders
            {
                public static class PlaceOrder
                {
                    public sealed record Command(int CustomerId);

                    public static object Load(int id) => new Customers.{|#0:GetCustomer|}.Query(id);

                    public static object Shared() => new Shop.Presentation.Api.Common.Problems();
                }
            }
            """,
            Expect(Rules.SliceReference, 0, "Orders", "Shop.Presentation.Api.Features.Customers.GetCustomer", "Customers"));

    [Test]
    public Task Handlers_endpoints_and_entities_must_be_sealed() =>
        Analyze<TypeRulesAnalyzer>(null, Sources.Onion.Replace("internal sealed class CreateOrderHandler", "internal class {|#0:CreateOrderHandler|}", StringComparison.Ordinal) + NextFile + """
            namespace Shop.Domain
            {
                public abstract class Entity { }
                public abstract class AuditedEntity : Entity { }
                public class {|#1:Order|} : AuditedEntity { }
            }
            """,
            Expect(Rules.MustBeSealed, 0, "CreateOrderHandler", "IRequestHandler"),
            Expect(Rules.MustBeSealed, 1, "Order", "Entity"));

    [Test]
    public Task Slice_types_outside_the_features_namespace_are_reported() =>
        Analyze<TypeRulesAnalyzer>(null, Sources.FluentValidation + NextFile + Sources.VerticalSlices + NextFile + """
            namespace Shop.Api.Common
            {
                public sealed class {|#0:HealthEndpoint|} : IEndpoint
                {
                    public void MapEndpoint(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder app) { }
                }
            }
            """,
            Expect(Rules.RequiredNamespace, 0, "HealthEndpoint", "IEndpoint", "Features"));

    [Test]
    public Task Names_without_their_suffix_are_reported() =>
        Analyze<TypeRulesAnalyzer>(null, Sources.Onion.Replace("internal sealed class GetOrderHandler(", "internal sealed class {|#0:GetOrder|}(", StringComparison.Ordinal),
            Expect(Rules.RequiredSuffix, 0, "GetOrder", "IRequestHandler", "Handler"));

    [Test]
    public Task Handlers_without_a_port_are_reported() =>
        Analyze<TypeRulesAnalyzer>(null, Sources.Onion.Replace("internal sealed class GetOrderHandler(IQueryDbContext db)", "internal sealed class {|#0:GetOrderHandler|}(ICommandDbContext db)", StringComparison.Ordinal),
            Expect(Rules.HandlerPort, 0, "GetOrderHandler", "IQueryHandler", "IQueryDbContext, *QueryRepository"));

    [Test]
    public Task Template_shapes_have_no_violations() =>
        Analyze<TypeRulesAnalyzer>(null, Sources.FluentValidation + NextFile + Sources.VerticalSlices + NextFile + Sources.Onion);

    [Test]
    public Task Rules_can_be_switched_off_in_editorconfig() =>
        Analyze<TypeRulesAnalyzer>("""
            root = true

            [*.cs]
            vbb_sealed_types =
            vbb_required_suffixes =
            """, Sources.Onion.Replace("internal sealed class GetOrderHandler(", "internal class GetOrder(", StringComparison.Ordinal));

    private static DiagnosticResult Expect(Microsoft.CodeAnalysis.DiagnosticDescriptor rule, int location, params object[] arguments) =>
        new DiagnosticResult(rule).WithLocation(location).WithArguments(arguments);

    private static Task Analyze<TAnalyzer>(string? editorConfig, string source, params DiagnosticResult[] expected)
        where TAnalyzer : DiagnosticAnalyzer, new()
    {
        var test = new CSharpAnalyzerTest<TAnalyzer, DefaultVerifier>
        {
            ReferenceAssemblies = Compilations.RuntimeReferences,
        };
        foreach (var file in source.Split(NextFile))
        {
            test.TestState.Sources.Add(file);
        }

        test.TestState.AdditionalReferences.AddRange(Compilations.References);
        if (editorConfig is not null)
        {
            test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", editorConfig));
        }

        test.ExpectedDiagnostics.AddRange(expected);
        return test.RunAsync();
    }
}
