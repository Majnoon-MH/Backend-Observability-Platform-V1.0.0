using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace ObservabilityPlatform.Testing.Logging;

/// <summary>
/// Keeps every log line the API writes, at every level, with its structured values, scopes and exceptions, so
/// secret-leak canaries can check that no token, key or secret is ever logged (TESTING.md section 5).
/// </summary>
public sealed class CapturedLogs : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _lines = new();

    public IReadOnlyList<string> Lines => [.. _lines];

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _lines);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            lines.Enqueue($"scope {category}: {Describe(state)}");
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            lines.Enqueue($"{logLevel} {category}[{eventId.Id}]: {formatter(state, exception)} | {Describe(state)} | {exception}");
        }

        private static string Describe(object? state)
        {
            if (state is not IEnumerable<KeyValuePair<string, object?>> values)
            {
                return Convert.ToString(state, CultureInfo.InvariantCulture) ?? string.Empty;
            }

            var text = new StringBuilder();
            foreach (var (key, value) in values)
            {
                text.Append(key).Append('=').Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append("; ");
            }

            return text.ToString();
        }
    }
}
