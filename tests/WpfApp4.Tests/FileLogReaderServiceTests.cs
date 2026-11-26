using System.IO;
using Microsoft.Extensions.Logging;
using WpfApp4.Configuration;
using WpfApp4.Services;
using WpfApp4.Services.Logging;
using Xunit;

namespace WpfApp4.Tests;

public sealed class FileLogReaderServiceTests : IDisposable
{
    private readonly string _tempDirectory;

    public FileLogReaderServiceTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"WpfApp4LogReaderTests_{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ReadLogsAsync_ReadsOpenLogFileAndSupportsLevelAndSearchFiltering()
    {
        LoggingOptions options = new()
        {
            LogDirectory = _tempDirectory,
            MinimumLevel = LogLevel.Information,
            RetentionDays = 7
        };

        using FileLoggerProvider provider = new(options);
        ILogger logger = provider.CreateLogger("WpfApp4.SampleCategory");
        logger.Log(LogLevel.Information, default, "Startup finished", null, static (s, _) => s);
        logger.Log(LogLevel.Warning, default, "Cache miss detected", null, static (s, _) => s);
        logger.Log(
            LogLevel.Error,
            default,
            "Database failed",
            new InvalidOperationException("Connection lost"),
            static (s, _) => s);

        // FileLoggerProvider still holds the active log file open with FileShare.Read.
        FileLogReaderService reader = new(_tempDirectory);

        IReadOnlyList<LogEntry> all = await reader.ReadLogsAsync();
        Assert.Equal(3, all.Count);
        Assert.Contains(all, e => e.Level == LogLevel.Error && (e.ExceptionText?.Contains("Connection lost", StringComparison.Ordinal) ?? false));

        IReadOnlyList<LogEntry> warningsPlus = await reader.ReadLogsAsync(minimumLevel: LogLevel.Warning);
        Assert.Equal(2, warningsPlus.Count);
        Assert.All(warningsPlus, e => Assert.True(e.Level >= LogLevel.Warning));

        IReadOnlyList<LogEntry> searched = await reader.ReadLogsAsync(searchText: "Connection lost");
        LogEntry match = Assert.Single(searched);
        Assert.Equal(LogLevel.Error, match.Level);
        Assert.Equal("Database failed", match.Message);
    }

    [Fact]
    public async Task ReadLogsAsync_WhenDirectoryMissing_ReturnsEmptyList()
    {
        FileLogReaderService reader = new(Path.Combine(_tempDirectory, "Missing"));
        IReadOnlyList<LogEntry> entries = await reader.ReadLogsAsync();
        Assert.Empty(entries);
    }
}
