using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Vercuski.BuildingBlocks.Tests;

/// <summary>Keeps every log message together with the scope values that were active.</summary>
internal sealed class RecordingLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private readonly ConcurrentQueue<(string Message, List<KeyValuePair<string, object>> Scopes)> _entries = new();
    private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

    public IEnumerable<string> Messages => _entries.Select(entry => entry.Message);

    public List<KeyValuePair<string, object>> ScopesOf(string message) =>
        _entries.First(entry => entry.Message == message).Scopes;

    public ILogger CreateLogger(string categoryName) => new Logger(this);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

    public void Dispose()
    {
    }

    private sealed class Logger(RecordingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => owner._scopes.Push(state);

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var scopes = new List<KeyValuePair<string, object>>();
            owner._scopes.ForEachScope(
                static (scope, list) =>
                {
                    if (scope is IEnumerable<KeyValuePair<string, object>> values)
                    {
                        list.AddRange(values);
                    }
                },
                scopes);
            owner._entries.Enqueue((formatter(state, exception), scopes));
        }
    }
}
