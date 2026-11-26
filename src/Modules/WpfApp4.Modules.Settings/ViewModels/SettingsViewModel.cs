using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class SettingsViewModel : ViewModelBase
{
    private const string DiagnosticsModuleId = "diagnostics";

    private readonly IThemeService _themeService;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly IShellService _shellService;
    private readonly INavigationService _navigationService;
    private readonly IModuleCatalog _moduleCatalog;
    private readonly ILogger<SettingsViewModel> _logger;
    private bool _isSyncing;
    private string? _statusFeedbackKey;

    public SettingsViewModel(
        IThemeService themeService,
        IUserSettingsService userSettingsService,
        IAppVersionProvider versionProvider,
        ILocalizationService localizationService,
        IShellService shellService,
        INavigationService navigationService,
        IModuleCatalog moduleCatalog,
        IOptions<AppOptions> options,
        ILogger<SettingsViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(themeService);
        ArgumentNullException.ThrowIfNull(userSettingsService);
        ArgumentNullException.ThrowIfNull(versionProvider);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(shellService);
        ArgumentNullException.ThrowIfNull(navigationService);
        ArgumentNullException.ThrowIfNull(moduleCatalog);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _themeService = themeService;
        _userSettingsService = userSettingsService;
        _localizationService = localizationService;
        _shellService = shellService;
        _navigationService = navigationService;
        _moduleCatalog = moduleCatalog;
        _logger = logger;

        ApplicationTitle = options.Value.ApplicationTitle;
        ApplicationVersion = versionProvider.InformationalVersion;
        FrameworkDescription = RuntimeInformation.FrameworkDescription;
        BaseDirectory = AppContext.BaseDirectory;
        SettingsFilePath = _userSettingsService.SettingsFilePath;
        LogsDirectory = LoggingOptions.ResolveLogDirectory(options.Value.Logging);

        AvailableThemes =
        [
            new ThemeOption(AppTheme.System, _localizationService.GetThemeDisplayName(AppTheme.System)),
            new ThemeOption(AppTheme.Light, _localizationService.GetThemeDisplayName(AppTheme.Light)),
            new ThemeOption(AppTheme.Dark, _localizationService.GetThemeDisplayName(AppTheme.Dark))
        ];

        AvailableLanguages =
        [
            new LanguageOption("pl-PL", "Polski (pl-PL)"),
            new LanguageOption("en-US", "English (en-US)")
        ];

        ApplyFromSettings(_userSettingsService.Current);

        _themeService.ThemeChanged += OnThemeChanged;
        _localizationService.LanguageChanged += OnLanguageChanged;
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Settings_Title");

    public IReadOnlyList<ThemeOption> AvailableThemes { get; }

    public IReadOnlyList<LanguageOption> AvailableLanguages { get; }

    public string ApplicationTitle { get; }

    public string ApplicationVersion { get; }

    public string FrameworkDescription { get; }

    public string BaseDirectory { get; }

    public string SettingsFilePath { get; }

    public string LogsDirectory { get; }

    public bool IsDiagnosticsAvailable => GetDiagnosticsViewModelType() is not null;

    [ObservableProperty]
    public partial AppTheme SelectedTheme { get; set; }

    [ObservableProperty]
    public partial bool ShowStatusBar { get; set; }

    [ObservableProperty]
    public partial bool ConfirmBeforeExit { get; set; }

    [ObservableProperty]
    public partial bool MinimizeToTray { get; set; }

    [ObservableProperty]
    public partial int AutoSaveIntervalSeconds { get; set; }

    [ObservableProperty]
    public partial string SelectedLanguage { get; set; } = UserSettings.Default.Language;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(RevertCommand))]
    public partial bool HasUnsavedChanges { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string? ValidationMessage { get; set; }

    [ObservableProperty]
    public partial string? StatusFeedback { get; set; }

    private bool CanSave => HasUnsavedChanges && string.IsNullOrEmpty(ValidationMessage);

    public override void OnNavigatedTo()
    {
        if (!HasUnsavedChanges)
        {
            ApplyFromSettings(_userSettingsService.Current);
            ClearStatusFeedback();
        }
    }

    partial void OnSelectedThemeChanged(AppTheme value)
    {
        if (_isSyncing)
        {
            return;
        }

        _themeService.ApplyTheme(value);
        ClearStatusFeedback();
        UpdateDraftState();
    }

    partial void OnShowStatusBarChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        ClearStatusFeedback();
        UpdateDraftState();
    }

    partial void OnConfirmBeforeExitChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        ClearStatusFeedback();
        UpdateDraftState();
    }

    partial void OnMinimizeToTrayChanged(bool value)
    {
        if (_isSyncing)
        {
            return;
        }

        ClearStatusFeedback();
        UpdateDraftState();
    }

    partial void OnAutoSaveIntervalSecondsChanged(int value)
    {
        if (_isSyncing)
        {
            return;
        }

        ClearStatusFeedback();
        UpdateDraftState();
    }

    partial void OnSelectedLanguageChanged(string value)
    {
        if (_isSyncing)
        {
            return;
        }

        _localizationService.SetLanguage(value);
        ClearStatusFeedback();
        UpdateDraftState();
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        // Capture the draft here: the updater may run later, off the UI thread.
        AppTheme theme = SelectedTheme;
        bool showStatusBar = ShowStatusBar;
        bool confirmBeforeExit = ConfirmBeforeExit;
        bool minimizeToTray = MinimizeToTray;
        int autoSaveIntervalSeconds = AutoSaveIntervalSeconds;
        string language = string.IsNullOrWhiteSpace(SelectedLanguage)
            ? UserSettings.Default.Language
            : SelectedLanguage;

        UserSettings updated = await _userSettingsService.UpdateAsync(
            current => current with
            {
                Theme = theme,
                ShowStatusBar = showStatusBar,
                ConfirmBeforeExit = confirmBeforeExit,
                MinimizeToTray = minimizeToTray,
                AutoSaveIntervalSeconds = autoSaveIntervalSeconds,
                Language = language
            },
            cancellationToken).ConfigureAwait(true);
        _themeService.ApplyTheme(updated.Theme);
        _localizationService.SetLanguage(updated.Language);
        ApplyFromSettings(updated);
        SetStatusFeedback("Settings_SavedFeedback");
        LogSettingsSaved(_logger, updated.Theme, updated.Language, updated.AutoSaveIntervalSeconds);
    }

    [RelayCommand(CanExecute = nameof(HasUnsavedChanges))]
    private void Revert()
    {
        UserSettings saved = _userSettingsService.Current;
        ApplyFromSettings(saved);
        _themeService.ApplyTheme(saved.Theme);
        _localizationService.SetLanguage(saved.Language);
        ClearStatusFeedback();
        LogSettingsReverted(_logger);
    }

    [RelayCommand]
    private async Task ResetDefaultsAsync(CancellationToken cancellationToken)
    {
        UserSettings defaults = await _userSettingsService.ResetToDefaultsAsync(cancellationToken).ConfigureAwait(true);
        ApplyFromSettings(defaults);
        _themeService.ApplyTheme(defaults.Theme);
        _localizationService.SetLanguage(defaults.Language);
        SetStatusFeedback("Settings_ResetFeedback");
        LogSettingsReset(_logger);
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        Directory.CreateDirectory(LogsDirectory);
        _shellService.OpenFolder(LogsDirectory);
    }

    [RelayCommand(CanExecute = nameof(CanOpenDiagnostics))]
    private async Task OpenDiagnosticsAsync()
    {
        if (GetDiagnosticsViewModelType() is { } viewModelType)
        {
            await _navigationService.NavigateToAsync(viewModelType).ConfigureAwait(true);
        }
    }

    private bool CanOpenDiagnostics() => IsDiagnosticsAvailable;

    private Type? GetDiagnosticsViewModelType()
    {
        if (!_moduleCatalog.IsModuleLoaded(DiagnosticsModuleId))
        {
            return null;
        }

        IAppModule? module = _moduleCatalog.GetModule(DiagnosticsModuleId);
        if (module is null)
        {
            return null;
        }

        IReadOnlyList<ModuleNavigationDescriptor> navigationItems = module.GetNavigationItems();
        return navigationItems.Count > 0 ? navigationItems[0].ViewModelType : null;
    }

    private void OnThemeChanged(object? sender, AppTheme theme)
    {
        if (SelectedTheme == theme)
        {
            return;
        }

        _isSyncing = true;
        try
        {
            SelectedTheme = theme;
        }
        finally
        {
            _isSyncing = false;
        }

        UpdateDraftState();
    }

    private void OnLanguageChanged(object? sender, CultureInfo culture)
    {
        OnPropertyChanged(nameof(Title));

        foreach (ThemeOption themeOption in AvailableThemes)
        {
            themeOption.Label = _localizationService.GetThemeDisplayName(themeOption.Value);
        }

        UpdateDraftState();

        if (_statusFeedbackKey is not null)
        {
            StatusFeedback = _localizationService.GetString(_statusFeedbackKey);
        }
    }

    private void ApplyFromSettings(UserSettings settings)
    {
        _isSyncing = true;
        try
        {
            SelectedTheme = settings.Theme;
            ShowStatusBar = settings.ShowStatusBar;
            ConfirmBeforeExit = settings.ConfirmBeforeExit;
            MinimizeToTray = settings.MinimizeToTray;
            AutoSaveIntervalSeconds = settings.AutoSaveIntervalSeconds;
            SelectedLanguage = settings.Language;
        }
        finally
        {
            _isSyncing = false;
        }

        UpdateDraftState();
    }

    private void UpdateDraftState()
    {
        ValidationMessage = AutoSaveIntervalSeconds is < UserSettings.MinAutoSaveSeconds or > UserSettings.MaxAutoSaveSeconds
            ? _localizationService.Format("Settings_AutoSaveValidationFormat", UserSettings.MinAutoSaveSeconds, UserSettings.MaxAutoSaveSeconds)
            : null;

        UserSettings saved = _userSettingsService.Current;
        HasUnsavedChanges =
            SelectedTheme != saved.Theme
            || ShowStatusBar != saved.ShowStatusBar
            || ConfirmBeforeExit != saved.ConfirmBeforeExit
            || MinimizeToTray != saved.MinimizeToTray
            || AutoSaveIntervalSeconds != saved.AutoSaveIntervalSeconds
            || !string.Equals(SelectedLanguage, saved.Language, StringComparison.Ordinal);
    }

    private void SetStatusFeedback(string key)
    {
        _statusFeedbackKey = key;
        StatusFeedback = _localizationService.GetString(key);
    }

    private void ClearStatusFeedback()
    {
        _statusFeedbackKey = null;
        StatusFeedback = null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Settings saved (Theme={Theme}, Language={Language}, AutoSaveSeconds={AutoSaveSeconds}).")]
    private static partial void LogSettingsSaved(ILogger logger, AppTheme theme, string language, int autoSaveSeconds);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Settings draft reverted to saved values.")]
    private static partial void LogSettingsReverted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Settings reset to defaults.")]
    private static partial void LogSettingsReset(ILogger logger);
}
