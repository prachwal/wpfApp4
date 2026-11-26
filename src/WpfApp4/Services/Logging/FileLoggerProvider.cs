using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;

namespace WpfApp4.Services.Logging;

[ProviderAlias("File")]
public sealed class FileLoggerProvider : ILoggerProvider, ISupportExternalScope
{
    private const string FilePrefix = "app-";
    private const string FileExtension = ".log";
    private const string DateFormat = "yyyyMMdd";

    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new(StringComparer.Ordinal);
    private readonly Lock _writeLock = new();
    private readonly TimeProvider _timeProvider;
    private readonly int _retentionDays;

    private IExternalScopeProvider _scopeProvider = new LoggerExternalScopeProvider();
    private StreamWriter? _writer;
    private DateOnly _currentFileDate;
    private bool _disposed;

    [ActivatorUtilitiesConstructor]
    public FileLoggerProvider(IOptions<AppOptions> options, TimeProvider timeProvider)
        : this(options?.Value.Logging ?? new LoggingOptions(), timeProvider, enforceMinimumLevel: false)
    {
    }

    public FileLoggerProvider(LoggingOptions options, TimeProvider? timeProvider = null)
        : this(options, timeProvider, enforceMinimumLevel: true)
    {
    }

    private FileLoggerProvider(LoggingOptions options, TimeProvider? timeProvider, bool enforceMinimumLevel)
    {
        ArgumentNullException.ThrowIfNull(options);

        _timeProvider = timeProvider ?? TimeProvider.System;
        LogDirectory = ResolveLogDirectory(options);
        MinimumLevel = enforceMinimumLevel
            ? (Enum.IsDefined(options.MinimumLevel) ? options.MinimumLevel : LogLevel.Information)
            : LogLevel.Trace;
        _retentionDays = options.RetentionDays;

        Directory.CreateDirectory(LogDirectory);
        CleanupExpiredLogs(_timeProvider.GetLocalNow());
    }

    public string LogDirectory { get; }

    public LogLevel MinimumLevel { get; }

    internal IExternalScopeProvider ScopeProvider => _scopeProvider;

    public void SetScopeProvider(IExternalScopeProvider scopeProvider)
    {
        ArgumentNullException.ThrowIfNull(scopeProvider);
        _scopeProvider = scopeProvider;
    }

    public static string ResolveLogDirectory(LoggingOptions? options)
    {
        if (options is not null && !string.IsNullOrWhiteSpace(options.LogDirectory))
        {
            return options.LogDirectory.Trim();
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "WpfApp4", "Logs");
    }

    public ILogger CreateLogger(string categoryName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(categoryName);

        return _loggers.GetOrAdd(categoryName, name => new FileLogger(name, this));
    }

    internal void WriteEntry(LogLevel logLevel, string categoryName, string message, Exception? exception)
    {
        DateTimeOffset timestamp = _timeProvider.GetLocalNow();
        string formattedLine = FormatLine(timestamp, logLevel, categoryName, message, exception);

        lock (_writeLock)
        {
            if (_disposed)
            {
                return;
            }

            DateOnly entryDate = DateOnly.FromDateTime(timestamp.DateTime);
            EnsureWriterForDate(entryDate, timestamp);
            _writer?.WriteLine(formattedLine);
        }
    }

    public void Dispose()
    {
        lock (_writeLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }

        _loggers.Clear();
    }

    private void EnsureWriterForDate(DateOnly entryDate, DateTimeOffset timestamp)
    {
        if (_writer is not null && _currentFileDate == entryDate)
        {
            return;
        }

        _writer?.Dispose();
        _writer = null;

        Directory.CreateDirectory(LogDirectory);
        string fileName = string.Create(
            CultureInfo.InvariantCulture,
            $"{FilePrefix}{entryDate.ToString(DateFormat, CultureInfo.InvariantCulture)}{FileExtension}");
        string filePath = Path.Combine(LogDirectory, fileName);

        FileStream stream = new(filePath, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize: 4096);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = true
        };
        _currentFileDate = entryDate;

        CleanupExpiredLogs(timestamp);
    }

    private void CleanupExpiredLogs(DateTimeOffset now)
    {
        if (_retentionDays <= 0 || !Directory.Exists(LogDirectory))
        {
            return;
        }

        DateOnly cutoffDate = DateOnly.FromDateTime(now.DateTime).AddDays(-_retentionDays);

        try
        {
            foreach (string filePath in Directory.EnumerateFiles(LogDirectory, $"{FilePrefix}*{FileExtension}"))
            {
                string fileName = Path.GetFileNameWithoutExtension(filePath);
                if (fileName.Length != FilePrefix.Length + DateFormat.Length
                    || !fileName.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ReadOnlySpan<char> datePart = fileName.AsSpan(FilePrefix.Length);
                if (!DateOnly.TryParseExact(datePart, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly fileDate))
                {
                    continue;
                }

                if (fileDate < cutoffDate)
                {
                    try
                    {
                        File.Delete(filePath);
                    }
                    catch (IOException)
                    {
                        // Ignore files locked by external viewers.
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // Ignore files without delete permission.
                    }
                }
            }
        }
        catch (IOException)
        {
            // Ignore transient directory enumeration failures.
        }
        catch (UnauthorizedAccessException)
        {
            // Ignore directory access failures during retention cleanup.
        }
    }

    private static string FormatLine(
        DateTimeOffset timestamp,
        LogLevel logLevel,
        string categoryName,
        string message,
        Exception? exception)
    {
        string levelTag = logLevel switch
        {
            LogLevel.Trace => "TRC",
            LogLevel.Debug => "DBG",
            LogLevel.Information => "INF",
            LogLevel.Warning => "WRN",
            LogLevel.Error => "ERR",
            LogLevel.Critical => "CRT",
            _ => "NON"
        };

        string header = string.Create(
            CultureInfo.InvariantCulture,
            $"{timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{levelTag}] {categoryName}: {message}");

        return exception is null
            ? header
            : $"{header}{Environment.NewLine}{exception}";
    }
}
