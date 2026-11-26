using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class LogLevelFilterOption : ObservableObject
{
    public LogLevelFilterOption(LogLevel? level, string label)
    {
        Level = level;
        Label = label;
    }

    public LogLevel? Level { get; }

    [ObservableProperty]
    public partial string Label { get; set; }
}

public sealed partial class DiagnosticsViewModel : ViewModelBase
{
    private readonly ILogReaderService _logReaderService;
    private readonly IShellService _shellService;
    private readonly IClipboardService _clipboardService;
    private readonly INotificationService _notificationService;
    private readonly IAppVersionProvider _versionProvider;
    private readonly ILocalizationService _localizationService;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILogger<DiagnosticsViewModel> _logger;
    private readonly string _applicationTitle;
    private IReadOnlyList<LogEntry> _allEntries = [];

    public DiagnosticsViewModel(
        ILogReaderService logReaderService,
        IShellService shellService,
        IClipboardService clipboardService,
        INotificationService notificationService,
        IAppVersionProvider versionProvider,
        ILocalizationService localizationService,
        IUserSettingsService userSettingsService,
        IOptions<AppOptions> options,
        ILogger<DiagnosticsViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(logReaderService);
        ArgumentNullException.ThrowIfNull(shellService);
        ArgumentNullException.ThrowIfNull(clipboardService);
        ArgumentNullException.ThrowIfNull(notificationService);
        ArgumentNullException.ThrowIfNull(versionProvider);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _logReaderService = logReaderService;
        _shellService = shellService;
        _clipboardService = clipboardService;
        _notificationService = notificationService;
        _versionProvider = versionProvider;
        _localizationService = localizationService;
        _userSettingsService = userSettingsService;
        _logger = logger;
        _applicationTitle = options.Value.ApplicationTitle;

        AvailableLogLevels =
        [
            new LogLevelFilterOption(null, _localizationService.GetString("Diagnostics_LevelAll")),
            new LogLevelFilterOption(LogLevel.Information, _localizationService.GetString("Diagnostics_LevelInformation")),
            new LogLevelFilterOption(LogLevel.Warning, _localizationService.GetString("Diagnostics_LevelWarning")),
            new LogLevelFilterOption(LogLevel.Error, _localizationService.GetString("Diagnostics_LevelError")),
            new LogLevelFilterOption(LogLevel.Critical, _localizationService.GetString("Diagnostics_LevelCritical"))
        ];

        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Diagnostics_Title");

    public string LogDirectory => _logReaderService.LogDirectory;

    public ObservableCollection<LogEntry> Entries { get; } = [];

    public IReadOnlyList<LogLevelFilterOption> AvailableLogLevels { get; }

    [ObservableProperty]
    public partial LogLevel? SelectedMinimumLevel { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    public bool HasEntries => Entries.Count > 0;

    public string SummaryText => _localizationService.Format("Diagnostics_SummaryFormat", Entries.Count);

    public bool HasActiveFilter =>
        SelectedMinimumLevel.HasValue || !string.IsNullOrWhiteSpace(SearchText);

    public string EmptyTitle => HasActiveFilter
        ? _localizationService.GetString("Diagnostics_EmptyFilterTitle")
        : _localizationService.GetString("Diagnostics_EmptyTitle");

    public string EmptyDescription => HasActiveFilter
        ? _localizationService.GetString("Diagnostics_EmptyFilterDescription")
        : _localizationService.GetString("Diagnostics_EmptyDescription");

    public string? EmptyActionText => HasActiveFilter
        ? _localizationService.GetString("Diagnostics_ClearFilterButton")
        : null;

    public override void OnNavigatedTo()
    {
        _ = RefreshAsync();
    }

    partial void OnSelectedMinimumLevelChanged(LogLevel? value)
    {
        ApplyFilters();
    }

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilters();
    }

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        IsLoading = true;
        try
        {
            _allEntries = await _logReaderService
                .ReadLogsAsync(minimumLevel: null, searchText: null, cancellationToken)
                .ConfigureAwait(true);

            ApplyFilters();
            LogDiagnosticsRefreshed(_logger, _allEntries.Count, Entries.Count);
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        SelectedMinimumLevel = null;
        SearchText = string.Empty;
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        Directory.CreateDirectory(LogDirectory);
        if (!_shellService.OpenFolder(LogDirectory))
        {
            LogOpenLogsFolderFailed(_logger, LogDirectory);
            _notificationService.ShowWarning(
                _localizationService.GetString("Diagnostics_LogsOpenFailedTitle"),
                _localizationService.GetString("Diagnostics_LogsOpenFailedMessage"));
        }
    }

    [RelayCommand]
    private void CopyEnvironmentReport()
    {
        string report = BuildEnvironmentReport();
        _clipboardService.SetText(report);
        LogEnvironmentReportCopied(_logger);
        _notificationService.ShowSuccess(
            _localizationService.GetString("Diagnostics_ReportCopiedTitle"),
            _localizationService.GetString("Diagnostics_ReportCopiedMessage"));
    }

    private void ApplyFilters()
    {
        IEnumerable<LogEntry> filtered = _allEntries;

        if (SelectedMinimumLevel.HasValue)
        {
            LogLevel minLevel = SelectedMinimumLevel.Value;
            filtered = filtered.Where(entry => entry.Level >= minLevel);
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            string query = SearchText.Trim();
            filtered = filtered.Where(entry =>
                entry.Category.Contains(query, StringComparison.OrdinalIgnoreCase)
                || entry.Message.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (entry.ExceptionText?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        Entries.Clear();
        foreach (LogEntry entry in filtered)
        {
            Entries.Add(entry);
        }

        NotifyViewPropertiesChanged();
    }

    private string BuildEnvironmentReport()
    {
        UserSettings settings = _userSettingsService.Current;
        StringBuilder sb = new();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Application: {_applicationTitle}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Version: {_versionProvider.InformationalVersion} (File: {_versionProvider.FileVersion})");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Runtime: {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Theme: {settings.Theme}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Language: {settings.Language}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"BaseDirectory: {AppContext.BaseDirectory}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"SettingsFile: {_userSettingsService.SettingsFilePath}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"LogDirectory: {LogDirectory}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"LoadedLogEntries: {_allEntries.Count} (Filtered: {Entries.Count})");
        sb.AppendLine(CultureInfo.InvariantCulture, $"GeneratedUtc: {DateTimeOffset.UtcNow:O}");
        return sb.ToString().TrimEnd();
    }

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        OnPropertyChanged(nameof(Title));

        foreach (LogLevelFilterOption option in AvailableLogLevels)
        {
            option.Label = option.Level switch
            {
                null => _localizationService.GetString("Diagnostics_LevelAll"),
                LogLevel.Information => _localizationService.GetString("Diagnostics_LevelInformation"),
                LogLevel.Warning => _localizationService.GetString("Diagnostics_LevelWarning"),
                LogLevel.Error => _localizationService.GetString("Diagnostics_LevelError"),
                LogLevel.Critical => _localizationService.GetString("Diagnostics_LevelCritical"),
                _ => _localizationService.GetString("Diagnostics_LevelAll")
            };
        }

        NotifyViewPropertiesChanged();
    }

    private void NotifyViewPropertiesChanged()
    {
        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(HasActiveFilter));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyDescription));
        OnPropertyChanged(nameof(EmptyActionText));
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Diagnostics refreshed {TotalCount} log entries ({FilteredCount} shown).")]
    private static partial void LogDiagnosticsRefreshed(ILogger logger, int totalCount, int filteredCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to open logs folder '{LogDirectory}'.")]
    private static partial void LogOpenLogsFolderFailed(ILogger logger, string logDirectory);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Copied environment diagnostics report to clipboard.")]
    private static partial void LogEnvironmentReportCopied(ILogger logger);
}
