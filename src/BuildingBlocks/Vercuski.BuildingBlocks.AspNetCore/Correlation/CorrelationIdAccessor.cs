namespace Vercuski.BuildingBlocks.AspNetCore.Correlation;

/// <summary>
/// Gives access to the correlation ID of the current operation. The value flows through the whole
/// async call chain, so it does not have to be passed as a parameter.
/// </summary>
/// <remarks>
/// <see cref="CorrelationIdMiddleware"/> sets it for every HTTP request. A background worker sets it
/// itself, once per unit of work. It is safe as a singleton: concurrent flows never see each other's IDs.
/// </remarks>
public sealed class CorrelationIdAccessor
{
    private static readonly AsyncLocal<string?> Current = new();

#pragma warning disable CA1822 // Instance members on purpose, so that callers depend on the injected service.
    /// <summary>
    /// Gets the correlation ID of the current async flow, or <see cref="string.Empty"/> if none is set.
    /// </summary>
    public string CorrelationId => Current.Value ?? string.Empty;

    /// <summary>
    /// Sets the correlation ID for the current async flow and every flow it starts from here on.
    /// </summary>
    /// <param name="correlationId">The correlation ID.</param>
    /// <exception cref="ArgumentException"><paramref name="correlationId"/> is null, empty or whitespace.</exception>
    public void Set(string correlationId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);
        Current.Value = correlationId;
    }
#pragma warning restore CA1822
}
