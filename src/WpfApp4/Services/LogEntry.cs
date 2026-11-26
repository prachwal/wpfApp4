using Microsoft.Extensions.Logging;

namespace WpfApp4.Services;

public sealed record LogEntry(
    DateTimeOffset Timestamp,
    LogLevel Level,
    string Category,
    string Message,
    string? ExceptionText,
    string RawText);
