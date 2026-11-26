using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Diagnostics.Tests;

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

    private sealed class StubNotificationService : INotificationService
    {
        private readonly ObservableCollection<NotificationMessage> _items = [];

        public StubNotificationService()
        {
            Notifications = new ReadOnlyObservableCollection<NotificationMessage>(_items);
        }

        public ReadOnlyObservableCollection<NotificationMessage> Notifications { get; }

        public NotificationMessage Show(NotificationMessage message)
        {
            _items.Add(message);
            return message;
        }

        public NotificationMessage ShowInfo(string title, string message, string? actionLabel = null, Action? actionCallback = null, TimeSpan? duration = null) =>
            Show(new NotificationMessage { Title = title, Message = message, Severity = NotificationSeverity.Info, ActionLabel = actionLabel, ActionCallback = actionCallback, Duration = duration });

        public NotificationMessage ShowSuccess(string title, string message, string? actionLabel = null, Action? actionCallback = null, TimeSpan? duration = null) =>
            Show(new NotificationMessage { Title = title, Message = message, Severity = NotificationSeverity.Success, ActionLabel = actionLabel, ActionCallback = actionCallback, Duration = duration });

        public NotificationMessage ShowWarning(string title, string message, string? actionLabel = null, Action? actionCallback = null, TimeSpan? duration = null) =>
            Show(new NotificationMessage { Title = title, Message = message, Severity = NotificationSeverity.Warning, ActionLabel = actionLabel, ActionCallback = actionCallback, Duration = duration });

        public NotificationMessage ShowError(string title, string message, string? actionLabel = null, Action? actionCallback = null, TimeSpan? duration = null) =>
            Show(new NotificationMessage { Title = title, Message = message, Severity = NotificationSeverity.Error, ActionLabel = actionLabel, ActionCallback = actionCallback, Duration = duration });

        public void Dismiss(Guid id)
        {
            NotificationMessage? match = _items.FirstOrDefault(n => n.Id == id);
            if (match is not null)
            {
                _items.Remove(match);
            }
        }

        public void Clear() => _items.Clear();
    }

    private sealed class StubLocalizationService : ILocalizationService
    {
        private static readonly Dictionary<string, string> PolishStrings = new(StringComparer.Ordinal)
        {
            ["Diagnostics_Title"] = "Diagnostyka",
            ["Diagnostics_SummaryFormat"] = "Wyświetlono {0} wpisów logów",
            ["Diagnostics_LevelAll"] = "Wszystkie poziomy",
            ["Diagnostics_LevelInformation"] = "Informacje+",
            ["Diagnostics_LevelWarning"] = "Ostrzeżenia+",
            ["Diagnostics_LevelError"] = "Błędy+",
            ["Diagnostics_LevelCritical"] = "Krytyczne",
            ["Diagnostics_EmptyTitle"] = "Brak wpisów w logach",
            ["Diagnostics_EmptyDescription"] = "Wpisy logów aplikacji pojawią się tutaj po zapisaniu w katalogu logów.",
            ["Diagnostics_EmptyFilterTitle"] = "Brak pasujących wpisów",
            ["Diagnostics_EmptyFilterDescription"] = "Zmień filtr poziomu lub frazę wyszukiwania, aby zobaczyć więcej wpisów.",
            ["Diagnostics_ClearFilterButton"] = "Wyczyść filtry",
            ["Diagnostics_ReportCopiedTitle"] = "Skopiowano raport",
            ["Diagnostics_ReportCopiedMessage"] = "Raport diagnostyczny środowiska został skopiowany do schowka.",
            ["Diagnostics_LogsOpenFailedTitle"] = "Nie można otworzyć folderu logów",
            ["Diagnostics_LogsOpenFailedMessage"] = "Nie udało się uruchomić Eksploratora plików dla skonfigurowanego katalogu logów."
        };

        private static readonly Dictionary<string, string> EnglishStrings = new(StringComparer.Ordinal)
        {
            ["Diagnostics_Title"] = "Diagnostics",
            ["Diagnostics_SummaryFormat"] = "Showing {0} log entries",
            ["Diagnostics_LevelAll"] = "All levels",
            ["Diagnostics_LevelInformation"] = "Information+",
            ["Diagnostics_LevelWarning"] = "Warning+",
            ["Diagnostics_LevelError"] = "Error+",
            ["Diagnostics_LevelCritical"] = "Critical",
            ["Diagnostics_EmptyTitle"] = "No log entries found",
            ["Diagnostics_EmptyDescription"] = "Application log entries will appear here once written to the logs directory.",
            ["Diagnostics_EmptyFilterTitle"] = "No matching log entries",
            ["Diagnostics_EmptyFilterDescription"] = "Adjust the severity filter or search query to see more entries.",
            ["Diagnostics_ClearFilterButton"] = "Clear filters",
            ["Diagnostics_ReportCopiedTitle"] = "Report copied",
            ["Diagnostics_ReportCopiedMessage"] = "Environment diagnostics report was copied to the clipboard.",
            ["Diagnostics_LogsOpenFailedTitle"] = "Cannot open logs folder",
            ["Diagnostics_LogsOpenFailedMessage"] = "Unable to launch File Explorer for the configured logs directory."
        };

        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("pl-PL");

        public string this[string key] => GetString(key);

        public event PropertyChangedEventHandler? PropertyChanged;

        public event EventHandler<CultureInfo>? LanguageChanged;

        public string GetString(string key)
        {
            Dictionary<string, string> table = CurrentCulture.Name == "en-US" ? EnglishStrings : PolishStrings;
            return table.TryGetValue(key, out string? value) ? value : key;
        }

        public string Format(string key, params object[] args) =>
            string.Format(CurrentCulture, GetString(key), args);

        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();

        public void SetLanguage(string cultureName)
        {
            CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentCulture)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            LanguageChanged?.Invoke(this, CurrentCulture);
        }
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
        StubNotificationService notificationService = new();
        StubLocalizationService localizationService = new();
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
