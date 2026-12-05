using Microsoft.Extensions.Logging;

namespace Qodrion.Tests.Shared;

/// <summary>
/// QODR-0159 — testlerde log kayıtlarını yakalayıp doğrulamak için basit ILogger.
/// QODR-0178 — log SCOPE'larını da yakalar (AsyncLocal): bir kaydın hangi korelasyon kimliğiyle işlendiği doğrulanabilir.
/// </summary>
public sealed class CapturingLogger<T> : ILogger<T>
{
    private static readonly AsyncLocal<object[]> CurrentScopes = new();

    private readonly object _gate = new();
    private readonly List<(LogLevel Level, string Message, Exception? Exception)> _entries = [];
    private readonly List<(LogLevel Level, string Message, object[] Scopes)> _scoped = [];

    public IReadOnlyList<(LogLevel Level, string Message, Exception? Exception)> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToList();
            }
        }
    }

    /// <summary>Her kayıt, yazıldığı andaki scope durumlarıyla birlikte.</summary>
    public IReadOnlyList<(LogLevel Level, string Message, object[] Scopes)> ScopedEntries
    {
        get
        {
            lock (_gate)
            {
                return _scoped.ToList();
            }
        }
    }

    public bool Contains(LogLevel level, string messagePart) =>
        Entries.Any(e => e.Level == level && e.Message.Contains(messagePart, StringComparison.OrdinalIgnoreCase));

    /// <summary>Verilen mesaj parçasını içeren kayıtlardan biri <c>CorrelationId</c> scope'una sahip mi (değeri eşleşiyor mu)?</summary>
    public bool HasCorrelationScope(string messagePart, string correlationId) =>
        ScopedEntries.Any(e => e.Message.Contains(messagePart, StringComparison.OrdinalIgnoreCase) && e.Scopes.Any(s =>
            s is IEnumerable<KeyValuePair<string, object>> pairs && pairs.Any(p => p.Key == "CorrelationId" && Equals(p.Value, correlationId))));

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        var previous = CurrentScopes.Value ?? [];
        CurrentScopes.Value = [.. previous, state];
        return new Pop(previous);
    }

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        var message = formatter(state, exception);
        lock (_gate)
        {
            _entries.Add((logLevel, message, exception));
            _scoped.Add((logLevel, message, CurrentScopes.Value ?? []));
        }
    }

    private sealed class Pop(object[] restore) : IDisposable
    {
        public void Dispose() => CurrentScopes.Value = restore;
    }
}
