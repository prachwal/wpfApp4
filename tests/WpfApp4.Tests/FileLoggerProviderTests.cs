using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging;
using WpfApp4.Configuration;
using WpfApp4.Services.Logging;
using Xunit;

namespace WpfApp4.Tests;

public sealed class FileLoggerProviderTests : IDisposable
{
    private readonly string _tempDirectory;

    public FileLoggerProviderTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"WpfApp4LogTests_{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    [Fact]
    public void Log_WritesFormattedEntriesAtOrAboveMinimumLevel()
    {
        DateTimeOffset now = new(2026, 11, 26, 14, 30, 0, TimeSpan.Zero);
        LoggingOptions options = new()
        {
            LogDirectory = _tempDirectory,
            MinimumLevel = LogLevel.Warning,
            RetentionDays = 7
        };

        using (FileLoggerProvider provider = new(options, new FixedTimeProvider(now)))
        {
            ILogger logger = provider.CreateLogger("WpfApp4.TestCategory");
            logger.Log(LogLevel.Information, default, "Ignored info", null, static (s, _) => s);
            logger.Log(LogLevel.Warning, default, "Disk space low", null, static (s, _) => s);
            logger.Log(
                LogLevel.Error,
                default,
                "Operation failed",
                new InvalidOperationException("Boom"),
                static (s, _) => s);
        }

        string logFilePath = Path.Combine(_tempDirectory, "app-20261126.log");
        Assert.True(File.Exists(logFilePath));

        string content = File.ReadAllText(logFilePath);
        Assert.DoesNotContain("Ignored info", content, StringComparison.Ordinal);
        Assert.Contains("[WRN] WpfApp4.TestCategory: Disk space low", content, StringComparison.Ordinal);
        Assert.Contains("[ERR] WpfApp4.TestCategory: Operation failed", content, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException: Boom", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Log_SupportsConcurrentWritesWithoutDataLoss()
    {
        DateTimeOffset now = new(2026, 11, 26, 10, 0, 0, TimeSpan.Zero);
        LoggingOptions options = new()
        {
            LogDirectory = _tempDirectory,
            MinimumLevel = LogLevel.Information,
            RetentionDays = 7
        };

        const int messageCount = 50;

        using (FileLoggerProvider provider = new(options, new FixedTimeProvider(now)))
        {
            ILogger logger = provider.CreateLogger("ConcurrencyTest");
            Task[] tasks = Enumerable.Range(0, messageCount)
                .Select(i => Task.Run(() =>
                {
                    string message = string.Create(CultureInfo.InvariantCulture, $"Entry-{i:D3}");
                    logger.Log(LogLevel.Information, default, message, null, static (s, _) => s);
                }))
                .ToArray();

            await Task.WhenAll(tasks);
        }

        string logFilePath = Path.Combine(_tempDirectory, "app-20261126.log");
        string[] lines = await File.ReadAllLinesAsync(logFilePath);
        Assert.Equal(messageCount, lines.Length);
    }

    [Fact]
    public void Initialization_DeletesLogsOlderThanRetentionDays()
    {
        Directory.CreateDirectory(_tempDirectory);

        string expiredLog = Path.Combine(_tempDirectory, "app-20261110.log");
        string boundaryLog = Path.Combine(_tempDirectory, "app-20261119.log");
        string recentLog = Path.Combine(_tempDirectory, "app-20261125.log");
        string unrelatedFile = Path.Combine(_tempDirectory, "notes.txt");

        File.WriteAllText(expiredLog, "old");
        File.WriteAllText(boundaryLog, "boundary");
        File.WriteAllText(recentLog, "recent");
        File.WriteAllText(unrelatedFile, "keep");

        DateTimeOffset now = new(2026, 11, 26, 8, 0, 0, TimeSpan.Zero);
        LoggingOptions options = new()
        {
            LogDirectory = _tempDirectory,
            MinimumLevel = LogLevel.Information,
            RetentionDays = 7
        };

        using FileLoggerProvider provider = new(options, new FixedTimeProvider(now));

        Assert.False(File.Exists(expiredLog));
        Assert.True(File.Exists(boundaryLog));
        Assert.True(File.Exists(recentLog));
        Assert.True(File.Exists(unrelatedFile));
    }

    [Fact]
    public void Log_FlushesImmediatelySoOpenFileIsReadableBeforeDispose()
    {
        DateTimeOffset now = new(2026, 11, 26, 15, 0, 0, TimeSpan.Zero);
        LoggingOptions options = new()
        {
            LogDirectory = _tempDirectory,
            MinimumLevel = LogLevel.Information,
            RetentionDays = 7
        };

        using FileLoggerProvider provider = new(options, new FixedTimeProvider(now));
        ILogger logger = provider.CreateLogger("AutoFlushTest");
        logger.Log(LogLevel.Information, default, "Immediate line", null, static (s, _) => s);

        string logFilePath = Path.Combine(_tempDirectory, "app-20261126.log");
        using FileStream stream = new(logFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using StreamReader reader = new(stream);
        string content = reader.ReadToEnd();

        Assert.Contains("[INF] AutoFlushTest: Immediate line", content, StringComparison.Ordinal);
    }

    [Fact]
    public void BeginScope_IncludesNestedScopeValuesUntilDisposed()
    {
        DateTimeOffset now = new(2026, 11, 26, 16, 0, 0, TimeSpan.Zero);
        LoggingOptions options = new()
        {
            LogDirectory = _tempDirectory,
            MinimumLevel = LogLevel.Information,
            RetentionDays = 7
        };

        using (FileLoggerProvider provider = new(options, new FixedTimeProvider(now)))
        {
            ILogger logger = provider.CreateLogger("ScopeTest");

            using (logger.BeginScope("Op=Save"))
            {
                using (logger.BeginScope("Item=42"))
                {
                    logger.Log(LogLevel.Information, default, "Nested message", null, static (s, _) => s);
                }

                logger.Log(LogLevel.Information, default, "Outer only", null, static (s, _) => s);
            }

            logger.Log(LogLevel.Information, default, "No scope", null, static (s, _) => s);
        }

        string logFilePath = Path.Combine(_tempDirectory, "app-20261126.log");
        string[] lines = File.ReadAllLines(logFilePath);

        Assert.Equal(3, lines.Length);
        Assert.Contains("[INF] ScopeTest: [Op=Save] [Item=42] Nested message", lines[0], StringComparison.Ordinal);
        Assert.Contains("[INF] ScopeTest: [Op=Save] Outer only", lines[1], StringComparison.Ordinal);
        Assert.Contains("[INF] ScopeTest: No scope", lines[2], StringComparison.Ordinal);
        Assert.DoesNotContain("[Op=Save]", lines[2], StringComparison.Ordinal);
    }
}
