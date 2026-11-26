using System.Text;
using Microsoft.Extensions.Logging;

namespace WpfApp4.Services.Logging;

public sealed class FileLogger : ILogger
{
    private readonly string _categoryName;
    private readonly FileLoggerProvider _provider;

    internal FileLogger(string categoryName, FileLoggerProvider provider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryName);
        ArgumentNullException.ThrowIfNull(provider);

        _categoryName = categoryName;
        _provider = provider;
    }

    public IDisposable BeginScope<TState>(TState state) where TState : notnull =>
        _provider.ScopeProvider.Push(state);

    public bool IsEnabled(LogLevel logLevel) =>
        logLevel != LogLevel.None && logLevel >= _provider.MinimumLevel;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);

        if (!IsEnabled(logLevel))
        {
            return;
        }

        string message = formatter(state, exception);
        if (string.IsNullOrEmpty(message) && exception is null)
        {
            return;
        }

        string? scopePrefix = FormatScopes();
        string fullMessage = scopePrefix is null
            ? message
            : string.IsNullOrEmpty(message)
                ? scopePrefix
                : $"{scopePrefix} {message}";

        _provider.WriteEntry(logLevel, _categoryName, fullMessage, exception);
    }

    private string? FormatScopes()
    {
        ScopeBuffer buffer = new();
        _provider.ScopeProvider.ForEachScope(
            static (scope, state) =>
            {
                string? text = scope?.ToString();
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                state.Builder ??= new StringBuilder();
                if (state.Builder.Length > 0)
                {
                    state.Builder.Append(' ');
                }

                state.Builder.Append('[').Append(text).Append(']');
            },
            buffer);

        return buffer.Builder is { Length: > 0 } ? buffer.Builder.ToString() : null;
    }

    private sealed class ScopeBuffer
    {
        public StringBuilder? Builder;
    }
}
