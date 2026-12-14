using System.Buffers;
using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Vercuski.BuildingBlocks.AspNetCore.Correlation;

/// <summary>
/// Gives every HTTP request a correlation ID: the caller's <see cref="HeaderName"/> header when it is
/// well formed (see <see cref="IsValid"/>), otherwise a new GUID.
/// </summary>
/// <remarks>
/// The ID is available from <see cref="CorrelationIdAccessor"/>, returned in the response header, added
/// to the current trace activity as <c>correlation.id</c>, and added to every log entry of the request
/// as a <c>CorrelationId</c> scope. Register it first in the pipeline with
/// <see cref="CorrelationIdExtensions.UseCorrelationId"/>, before <c>UseExceptionHandler()</c>, so that
/// error responses carry it too.
/// </remarks>
/// <param name="next">The next middleware in the pipeline.</param>
public sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    /// <summary>The request and response header that carries the correlation ID.</summary>
    public const string HeaderName = "X-Correlation-Id";

    /// <summary>The longest incoming correlation ID that is accepted.</summary>
    public const int MaxLength = 64;

    private static readonly SearchValues<char> AllowedCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_.:");

    /// <summary>
    /// Assigns the correlation ID and runs the rest of the pipeline.
    /// </summary>
    /// <param name="context">The current request.</param>
    /// <param name="accessor">Receives the correlation ID.</param>
    /// <param name="logger">The logger whose scope carries the correlation ID.</param>
    /// <returns>A task that completes when the rest of the pipeline has run.</returns>
    public async Task InvokeAsync(HttpContext context, CorrelationIdAccessor accessor, ILogger<CorrelationIdMiddleware> logger)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(accessor);

        var incoming = context.Request.Headers[HeaderName].ToString();
        var correlationId = IsValid(incoming) ? incoming : Guid.NewGuid().ToString();

        accessor.Set(correlationId);
        Activity.Current?.SetTag("correlation.id", correlationId);

        // Written just before the headers are sent rather than now, because UseExceptionHandler clears
        // the response, headers included, before it writes an error.
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }

    /// <summary>
    /// Determines whether a caller's correlation ID can be reused. It ends up in a response header and
    /// in logs, so only short values made of letters, digits, <c>-</c>, <c>_</c>, <c>.</c> and <c>:</c>
    /// are accepted.
    /// </summary>
    /// <param name="value">The incoming header value.</param>
    /// <returns><see langword="true"/> if <paramref name="value"/> is 1 to <see cref="MaxLength"/> allowed characters.</returns>
    public static bool IsValid(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= MaxLength
        && !value.AsSpan().ContainsAnyExcept(AllowedCharacters);
}
