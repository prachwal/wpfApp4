using Microsoft.Extensions.Logging;

namespace WpfApp4.Services;

public interface ILogReaderService
{
    string LogDirectory { get; }

    Task<IReadOnlyList<LogEntry>> ReadLogsAsync(
        LogLevel? minimumLevel = null,
        string? searchText = null,
        CancellationToken cancellationToken = default);
}
