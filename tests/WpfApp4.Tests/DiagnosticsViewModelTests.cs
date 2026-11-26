using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Tests;

public sealed class DiagnosticsViewModelTests : IDisposable
{
    private readonly string _tempDirectory;

    public DiagnosticsViewModelTests()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), $"WpfApp4DiagTests_{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    private sealed class StubLogReaderService(string logDirectory, IReadOnlyList<LogEntry> entries) : ILogReaderService
    {
        public string LogDirectory => logDirectory;

        public Task<IReadOnlyList<LogEntry>> ReadLogsAsync(
            LogLevel? minimumLevel = null,
            string? searchText = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(entries);
    }

    private sealed class StubShellService : IShellService
    {
        public string? LastOpenedFolder { get; private set; }

        public bool OpenFolder(string folderPath)
        {
            LastOpenedFolder = folderPath;
            return true;
        }

        public bool SelectFileInExplorer(string filePath) => true;

        public bool OpenUrl(string url) => true;
    }

    private sealed class StubClipboardService : IClipboardService
    {
        public string? CopiedText { get; private set; }

        public void SetText(string text) => CopiedText = text;

        public string? GetText() => CopiedText;

        public bool ContainsText() => CopiedText is not null;
    }

    private sealed class StubVersionProvider : IAppVersionProvider
    {
        public string InformationalVersion => "1.2.3";

        public string FileVersion => "1.2.3.0";
    }

    private sealed class StubUserSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; } = new() { Theme = AppTheme.Dark, Language = "en-US" };

        public string SettingsFilePath => @"C:\Temp\WpfApp4\settings.json";

        public event EventHandler<UserSettings>? SettingsChanged
        {
            add { }
            remove { }
        }

        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);

        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) =>
            Task.FromResult(updater(Current));

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
    }

    [Fact]
    public async Task RefreshFilterOpenLogsAndCopyReport_WorkAsExpected()
    {
        IReadOnlyList<LogEntry> sampleEntries =
        [
            new LogEntry(DateTimeOffset.UtcNow, LogLevel.Error, "Db", "Query failed", "SqlException", "raw1"),
            new LogEntry(DateTimeOffset.UtcNow.AddSeconds(-1), LogLevel.Warning, "Cache", "Slow response", null, "raw2"),
            new LogEntry(DateTimeOffset.UtcNow.AddSeconds(-2), LogLevel.Information, "App", "Started", null, "raw3")
        ];

        StubLogReaderService logReader = new(_tempDirectory, sampleEntries);
        StubShellService shellService = new();
        StubClipboardService clipboardService = new();
        NotificationService notificationService = new(NullLogger<NotificationService>.Instance);
        LocalizationService localizationService = new();
        localizationService.SetLanguage("en-US");

        DiagnosticsViewModel vm = new(
            logReader,
            shellService,
            clipboardService,
            notificationService,
            new StubVersionProvider(),
            localizationService,
            new StubUserSettingsService(),
            Options.Create(new AppOptions { ApplicationTitle = "WpfApp4" }),
            NullLogger<DiagnosticsViewModel>.Instance);

        await vm.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(3, vm.Entries.Count);
        Assert.True(vm.HasEntries);
        Assert.Equal("Showing 3 log entries", vm.SummaryText);

        vm.SelectedMinimumLevel = LogLevel.Warning;
        Assert.Equal(2, vm.Entries.Count);

        vm.SearchText = "SqlException";
        LogEntry single = Assert.Single(vm.Entries);
        Assert.Equal("Query failed", single.Message);

        vm.ClearFiltersCommand.Execute(null);
        Assert.Null(vm.SelectedMinimumLevel);
        Assert.Equal(string.Empty, vm.SearchText);
        Assert.Equal(3, vm.Entries.Count);

        vm.OpenLogsFolderCommand.Execute(null);
        Assert.Equal(_tempDirectory, shellService.LastOpenedFolder);
        Assert.True(Directory.Exists(_tempDirectory));

        vm.CopyEnvironmentReportCommand.Execute(null);
        Assert.NotNull(clipboardService.CopiedText);
        Assert.Contains("Application: WpfApp4", clipboardService.CopiedText, StringComparison.Ordinal);
        Assert.Contains("Version: 1.2.3", clipboardService.CopiedText, StringComparison.Ordinal);
        Assert.Single(notificationService.Notifications);

        localizationService.SetLanguage("pl-PL");
        Assert.Equal("Diagnostyka", vm.Title);
        Assert.Equal("Wyświetlono 3 wpisów logów", vm.SummaryText);
    }
}
