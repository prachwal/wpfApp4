using System.IO;
using WpfApp4.Services.Logging;
using Xunit;

namespace WpfApp4.Tests;

public sealed class BootstrapCrashLoggerTests : IDisposable
{
    private readonly string _tempDirectory;

    public BootstrapCrashLoggerTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"WpfApp4BootstrapCrashTests_{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    [Fact]
    public void TryWriteCrashLog_ValidDirectory_WritesTimestampedEntryAndReturnsPath()
    {
        InvalidOperationException exception = new("Host build failed");

        string? crashLogPath = BootstrapCrashLogger.TryWriteCrashLog(exception, _tempDirectory);

        string expectedPath = Path.Combine(_tempDirectory, "bootstrap-crash.log");
        Assert.Equal(expectedPath, crashLogPath);
        Assert.True(File.Exists(expectedPath));

        string content = File.ReadAllText(expectedPath);
        Assert.Contains("InvalidOperationException: Host build failed", content, StringComparison.Ordinal);
    }

    [Fact]
    public void TryWriteCrashLog_MultipleCalls_AppendsEntries()
    {
        _ = BootstrapCrashLogger.TryWriteCrashLog(new InvalidOperationException("First failure"), _tempDirectory);
        _ = BootstrapCrashLogger.TryWriteCrashLog(new ArgumentException("Second failure"), _tempDirectory);

        string crashLogPath = Path.Combine(_tempDirectory, "bootstrap-crash.log");
        string content = File.ReadAllText(crashLogPath);

        Assert.Contains("First failure", content, StringComparison.Ordinal);
        Assert.Contains("Second failure", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("invalid\0path")]
    public void TryWriteCrashLog_InvalidDirectory_ReturnsNullWithoutThrowing(string invalidDirectory)
    {
        string? crashLogPath = BootstrapCrashLogger.TryWriteCrashLog(
            new InvalidOperationException("Boom"),
            invalidDirectory);

        Assert.Null(crashLogPath);
    }
}
