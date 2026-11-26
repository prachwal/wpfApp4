using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services.Logging;

namespace WpfApp4.Services;

public sealed partial class FileLogReaderService : ILogReaderService
{
    private const string TimestampFormat = "yyyy-MM-dd HH:mm:ss.fff zzz";
    private readonly ILogger<FileLogReaderService> _logger;

    [ActivatorUtilitiesConstructor]
    public FileLogReaderService(IOptions<AppOptions> options, ILogger<FileLogReaderService> logger)
        : this(FileLoggerProvider.ResolveLogDirectory(options?.Value.Logging), logger)
    {
    }

    public FileLogReaderService(string logDirectory, ILogger<FileLogReaderService>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectory);
        LogDirectory = logDirectory.Trim();
        _logger = logger ?? NullLogger<FileLogReaderService>.Instance;
    }

    public string LogDirectory { get; }

    public async Task<IReadOnlyList<LogEntry>> ReadLogsAsync(
        LogLevel? minimumLevel = null,
        string? searchText = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(LogDirectory))
        {
            return [];
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(LogDirectory, "*.log");
        }
        catch (IOException ex)
        {
            LogDirectoryEnumFailed(_logger, LogDirectory, ex);
            return [];
        }
        catch (UnauthorizedAccessException ex)
        {
            LogDirectoryEnumFailed(_logger, LogDirectory, ex);
            return [];
        }

        Array.Sort(files, StringComparer.OrdinalIgnoreCase);

        List<LogEntry> allEntries = [];
        foreach (string filePath in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<LogEntry> fileEntries = await ReadFileAsync(filePath, cancellationToken).ConfigureAwait(false);
            allEntries.AddRange(fileEntries);
        }

        LogEntriesLoaded(_logger, allEntries.Count, files.Length);

        IEnumerable<LogEntry> filtered = allEntries;

        if (minimumLevel.HasValue)
        {
            LogLevel min = minimumLevel.Value;
            filtered = filtered.Where(entry => entry.Level >= min);
        }

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            string query = searchText.Trim();
            filtered = filtered.Where(entry =>
                entry.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                || entry.Message.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (entry.ExceptionText?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        return filtered
            .OrderByDescending(entry => entry.Timestamp)
            .ToArray();
    }

    private async Task<List<LogEntry>> ReadFileAsync(string filePath, CancellationToken cancellationToken)
    {
        List<LogEntry> entries = [];

        try
        {
            FileStream stream = new(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: 4096,
                useAsync: true);

            await using (stream.ConfigureAwait(false))
            {
                using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

                LogEntry? current = null;
                StringBuilder? exceptionBuilder = null;
                StringBuilder? rawBuilder = null;

                while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
                {
                    if (TryParseHeader(line, out DateTimeOffset timestamp, out LogLevel level, out string category, out string message))
                    {
                        FlushCurrent(entries, current, exceptionBuilder, rawBuilder);
                        current = new LogEntry(timestamp, level, category, message, null, line);
                        exceptionBuilder = null;
                        rawBuilder = new StringBuilder(line);
                    }
                    else if (current is not null)
                    {
                        exceptionBuilder ??= new StringBuilder();
                        if (exceptionBuilder.Length > 0)
                        {
                            exceptionBuilder.AppendLine();
                        }

                        exceptionBuilder.Append(line);
                        rawBuilder?.AppendLine().Append(line);
                    }
                    else if (!string.IsNullOrWhiteSpace(line))
                    {
                        entries.Add(new LogEntry(DateTimeOffset.MinValue, LogLevel.Information, string.Empty, line, null, line));
                    }
                }

                FlushCurrent(entries, current, exceptionBuilder, rawBuilder);
            }
        }
        catch (IOException ex)
        {
            LogFileReadFailed(_logger, filePath, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogFileReadFailed(_logger, filePath, ex);
        }

        return entries;
    }

    private static void FlushCurrent(
        List<LogEntry> entries,
        LogEntry? current,
        StringBuilder? exceptionBuilder,
        StringBuilder? rawBuilder)
    {
        if (current is null)
        {
            return;
        }

        string? exceptionText = exceptionBuilder is { Length: > 0 } ? exceptionBuilder.ToString() : null;
        string rawText = rawBuilder?.ToString() ?? current.RawText;

        entries.Add(current with
        {
            ExceptionText = exceptionText,
            RawText = rawText
        });
    }

    private static bool TryParseHeader(
        string line,
        out DateTimeOffset timestamp,
        out LogLevel level,
        out string category,
        out string message)
    {
        Match match = LogHeaderRegex().Match(line);
        if (!match.Success)
        {
            timestamp = default;
            level = LogLevel.Information;
            category = string.Empty;
            message = string.Empty;
            return false;
        }

        if (!DateTimeOffset.TryParseExact(
                match.Groups["ts"].ValueSpan,
                TimestampFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out timestamp))
        {
            level = LogLevel.Information;
            category = string.Empty;
            message = string.Empty;
            return false;
        }

        level = match.Groups["lvl"].Value switch
        {
            "TRC" => LogLevel.Trace,
            "DBG" => LogLevel.Debug,
            "INF" => LogLevel.Information,
            "WRN" => LogLevel.Warning,
            "ERR" => LogLevel.Error,
            "CRT" => LogLevel.Critical,
            "NON" => LogLevel.None,
            _ => LogLevel.Information
        };

        category = match.Groups["cat"].Value;
        message = match.Groups["msg"].Value;
        return true;
    }

    [GeneratedRegex(@"^(?<ts>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3} [+-]\d{2}:\d{2}) \[(?<lvl>[A-Z]{3})\] (?<cat>[^:]+): (?<msg>.*)$")]
    private static partial Regex LogHeaderRegex();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to enumerate log files in '{Directory}'.")]
    private static partial void LogDirectoryEnumFailed(ILogger logger, string directory, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read log file '{FilePath}'.")]
    private static partial void LogFileReadFailed(ILogger logger, string filePath, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Loaded {EntryCount} log entries from {FileCount} file(s).")]
    private static partial void LogEntriesLoaded(ILogger logger, int entryCount, int fileCount);
}
