using Factory.Sample.Api.Common;
using Factory.Sample.Application;
using Factory.Sample.Infrastructure;

namespace Factory.Sample.Api;

/// <summary>Builds the app, so that the tests can run it on a test server.</summary>
public static class SampleApp
{
    /// <summary>Creates the app. <paramref name="configure"/> runs before the services are added.</summary>
    public static WebApplication Create(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        builder.Services
            .AddApplication()
            .AddInfrastructure()
            .AddSlices();
        builder.Services.AddHealthChecks();

        var app = builder.Build();
        app.MapSlices();

        // What a deployment waits for before it counts as done (see docs/delivery-pipeline.md).
        app.MapHealthChecks("/health");
        return app;
    }
}
