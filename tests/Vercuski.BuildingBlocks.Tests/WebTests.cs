using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Vercuski.BuildingBlocks.AspNetCore.Correlation;
using Vercuski.BuildingBlocks.AspNetCore.HealthChecks;
using Vercuski.BuildingBlocks.AspNetCore.Versioning;

namespace Vercuski.BuildingBlocks.Tests;

/// <summary>Runs the ASP.NET Core package in a real pipeline, set up the way its README shows.</summary>
internal sealed class WebTests
{
    private RecordingLoggerProvider _logs = null!;
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    [SetUp]
    public async Task StartAsync()
    {
        _logs = new RecordingLoggerProvider();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders().AddProvider(_logs);
        builder.Services.AddCorrelationId();
        builder.Services.AddApplicationVersion(typeof(WebTests).Assembly);
        builder.Services.AddHealthChecks().AddChecksFromAssembly(typeof(WebTests).Assembly);

        _app = builder.Build();
        _app.UseCorrelationId();
        _app.UseExceptionHandler(error => error.Run(context => context.Response.WriteAsync("error")));
        _app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = HealthCheckResponseWriter.WriteAsync });
        _app.MapGet("/id", (CorrelationIdAccessor accessor, ILogger<WebTests> logger) =>
        {
#pragma warning disable CA1848, CA1873 // The test only needs a log entry, not a fast one.
            logger.LogInformation("handled");
#pragma warning restore CA1848, CA1873
            return $"{accessor.CorrelationId}|{Activity.Current?.GetTagItem("correlation.id")}";
        });
        _app.MapGet("/throw", string () => throw new InvalidOperationException("boom"));
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    [TearDown]
    public async Task StopAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
        _logs.Dispose();
    }

    [TestCase("order-123:abc_DEF.7")]
    [TestCase("a")]
    public async Task Reuses_a_valid_correlation_id(string id)
    {
        using var response = await SendAsync("/id", id);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ResponseId(response), Is.EqualTo(id));
            Assert.That(await response.Content.ReadAsStringAsync(), Does.StartWith(id + "|"));
            Assert.That(_logs.ScopesOf("handled"), Has.Member(new KeyValuePair<string, object>("CorrelationId", id)));
        }
    }

    [TestCase(null)]
    [TestCase("<script>")]
    [TestCase("a,b")]
    [TestCase("has space")]
    public async Task Replaces_a_missing_or_unsafe_correlation_id(string? id)
    {
        using var response = await SendAsync("/id", id);

        Assert.That(Guid.TryParse(ResponseId(response), out _), Is.True);
    }

    [Test]
    public async Task Error_responses_carry_the_correlation_id()
    {
        using var response = await SendAsync("/throw", "failed-1");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));
            Assert.That(ResponseId(response), Is.EqualTo("failed-1"));
        }
    }

    [Test]
    public void Correlation_ids_have_a_maximum_length()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(CorrelationIdMiddleware.IsValid(new string('a', CorrelationIdMiddleware.MaxLength)), Is.True);
            Assert.That(CorrelationIdMiddleware.IsValid(new string('a', CorrelationIdMiddleware.MaxLength + 1)), Is.False);
        }
    }

    [Test]
    public async Task The_trace_activity_is_tagged()
    {
        using var activity = new Activity("request").Start();
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIdMiddleware.HeaderName] = "trace-1";
        var middleware = new CorrelationIdMiddleware(_ => Task.CompletedTask);

        await middleware.InvokeAsync(
            context, new CorrelationIdAccessor(), _app.Services.GetRequiredService<ILogger<CorrelationIdMiddleware>>());

        Assert.That(activity.GetTagItem("correlation.id"), Is.EqualTo("trace-1"));
    }

    [Test]
    public async Task Concurrent_flows_keep_their_own_correlation_id()
    {
        var accessor = new CorrelationIdAccessor();

        var kept = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
        {
            accessor.Set($"flow-{i}");
            await Task.Delay(10);
            return accessor.CorrelationId == $"flow-{i}";
        })));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(kept, Is.All.True);
            Assert.That(accessor.CorrelationId, Is.Empty);
        }
    }

    [Test]
    public async Task Health_response_describes_the_application_and_every_check()
    {
        using var response = await SendAsync("/health", null);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var expected = ApplicationVersion.FromAssembly(typeof(WebTests).Assembly);
        var check = body.RootElement.GetProperty("results").GetProperty(nameof(DegradedCheck));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
            Assert.That(body.RootElement.GetProperty("status").GetString(), Is.EqualTo("Degraded"));
            Assert.That(body.RootElement.GetProperty("version").GetString(), Is.EqualTo(expected.SemanticVersion));
            Assert.That(check.GetProperty("description").GetString(), Is.EqualTo("Running slow."));
            Assert.That(check.GetProperty("data").GetProperty("latencyMs").GetInt32(), Is.EqualTo(250));
            Assert.That(check.GetProperty("data").GetProperty("lastError").ValueKind, Is.EqualTo(JsonValueKind.Null));
        }
    }

    [Test]
    public void The_version_is_logged_once_at_startup() =>
        Assert.That(_logs.Messages.Count(message => message.StartsWith("Starting ", StringComparison.Ordinal)), Is.EqualTo(1));

    private async Task<HttpResponseMessage> SendAsync(string path, string? correlationId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (correlationId is not null)
        {
            request.Headers.TryAddWithoutValidation(CorrelationIdMiddleware.HeaderName, correlationId);
        }

        return await _client.SendAsync(request);
    }

    private static string ResponseId(HttpResponseMessage response) =>
        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single();

    /// <summary>Found by the assembly scan.</summary>
    internal sealed class DegradedCheck : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(HealthCheckResult.Degraded(
                "Running slow.", data: new Dictionary<string, object> { ["latencyMs"] = 250, ["lastError"] = null! }));
    }
}
