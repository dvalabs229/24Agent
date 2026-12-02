using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace DvaLabs.Agent24.Web.Tests.Support;

/// <summary>Une ligne de journal : catégorie, niveau et message complet (exception comprise).</summary>
public sealed record LogEntry(string Category, LogLevel Level, string Message);

/// <summary>
/// Garde en mémoire tout ce que l'application journalise. N'ajoute aucun niveau : seules les entrées que les règles de
/// configuration laissent passer arrivent ici, donc ce que la production écrirait avec les mêmes réglages.
/// </summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public IReadOnlyList<LogEntry> Entries => _entries.ToArray();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _entries);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<LogEntry> sink) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            if (exception is not null)
                message += Environment.NewLine + exception;

            sink.Enqueue(new LogEntry(category, logLevel, message));
        }
    }
}
