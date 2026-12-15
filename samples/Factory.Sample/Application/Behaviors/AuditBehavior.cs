using Factory.Sample.Application.Abstractions;

namespace Factory.Sample.Application.Behaviors;

/// <summary>Records every request that passes through the pipeline, so the tests can see behaviors run.</summary>
public sealed class AuditLog
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _entries = new();

    /// <summary>Gets the requests seen so far, by type name.</summary>
    public IReadOnlyCollection<string> Entries => _entries;

    internal void Add(string entry) => _entries.Enqueue(entry);
}

internal sealed class AuditBehavior<TRequest, TResponse>(AuditLog log) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public Task<TResponse> Handle(TRequest request, Func<Task<TResponse>> continuation, CancellationToken cancellationToken)
    {
        log.Add(typeof(TRequest).Name);
        return continuation();
    }
}
