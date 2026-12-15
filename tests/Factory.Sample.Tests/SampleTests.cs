using System.Net;
using System.Net.Http.Json;
using Factory.Sample.Api;
using Factory.Sample.Api.Common;
using Factory.Sample.Application.Abstractions;
using Factory.Sample.Application.Actions.Orders.Commands;
using Factory.Sample.Application.Behaviors;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Factory.Sample.Tests;

/// <summary>
/// The sample has no hand-written registration of handlers, endpoints or validators and no reflection scan:
/// these tests show that the generated wiring finds all of them and that requests flow through it.
/// </summary>
internal sealed class SampleTests
{
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    [SetUp]
    public async Task StartAsync()
    {
        _app = SampleApp.Create([], builder => builder.WebHost.UseTestServer());
        await _app.StartAsync().ConfigureAwait(false);
        _client = _app.GetTestClient();
    }

    [TearDown]
    public async Task StopAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task Health_endpoint_reports_healthy()
    {
        using var response = await _client.GetAsync(new Uri("/health", UriKind.Relative)).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await response.Content.ReadAsStringAsync().ConfigureAwait(false), Is.EqualTo("Healthy"));
        }
    }

    [Test]
    public void Generated_registrations_include_every_slice_and_handler()
    {
        var services = _app.Services;
        using var scope = services.CreateScope();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(services.GetServices<IEndpoint>().Select(e => e.GetType().DeclaringType!.Name), Is.EquivalentTo(new[] { "PlaceOrder", "GetProduct" }));
            Assert.That(scope.ServiceProvider.GetService<Api.Features.Orders.PlaceOrder.Handler>(), Is.Not.Null);
            Assert.That(scope.ServiceProvider.GetService<Api.Features.Catalog.GetProduct.Handler>(), Is.Not.Null);
            Assert.That(scope.ServiceProvider.GetService<IValidator<Api.Features.Orders.PlaceOrder.Command>>(), Is.Not.Null);
            Assert.That(scope.ServiceProvider.GetService<IValidator<Api.Features.Catalog.GetProduct.Query>>(), Is.Not.Null);
            Assert.That(scope.ServiceProvider.GetService<IRequestHandler<CreateOrderRequest, int>>(), Is.Not.Null);
        }
    }

    [Test]
    public async Task Slice_endpoint_sends_requests_through_the_generated_dispatcher()
    {
        using var response = await _client.PostAsJsonAsync("/orders", new { Sku = "ABC-1", Quantity = 3 }).ConfigureAwait(false);
        var order = await response.Content.ReadFromJsonAsync<Api.Features.Orders.PlaceOrder.Response>().ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(order, Is.EqualTo(new Api.Features.Orders.PlaceOrder.Response(1, "ABC-1", 3)));
            Assert.That(_app.Services.GetRequiredService<AuditLog>().Entries, Is.EqualTo(new[] { "CreateOrderRequest", "GetOrderRequest" }));
        }
    }

    [Test]
    public async Task Generated_validator_registration_rejects_invalid_requests()
    {
        using var order = await _client.PostAsJsonAsync("/orders", new { Sku = "", Quantity = 0 }).ConfigureAwait(false);
        using var product = await _client.GetAsync(new Uri("/products/ABCDEFGHIJKLMNOPQRSTUVWXYZ", UriKind.Relative)).ConfigureAwait(false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(order.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(product.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }
    }

    [Test]
    public async Task Self_contained_slice_answers()
    {
        var product = await _client.GetFromJsonAsync<Api.Features.Catalog.GetProduct.Response>(new Uri("/products/ABC-1", UriKind.Relative)).ConfigureAwait(false);

        Assert.That(product, Is.EqualTo(new Api.Features.Catalog.GetProduct.Response("ABC-1", "Product ABC-1")));
    }

    [Test]
    public async Task Request_without_a_generated_route_fails_clearly()
    {
        using var scope = _app.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => sender.Send(new UnknownRequest())).ConfigureAwait(false);

        Assert.That(error!.Message, Does.Contain(nameof(UnknownRequest)));
    }

    // Declared here, outside the sample, so the sample's dispatcher has no route for it.
    private sealed record UnknownRequest : IAppRequest<int>;
}
