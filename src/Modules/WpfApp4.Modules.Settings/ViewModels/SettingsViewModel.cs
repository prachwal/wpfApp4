using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Modules;
using WpfApp4.Modules.Settings.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels.Controllers;

namespace WpfApp4.ViewModels;

public sealed partial class SettingsViewModel : ViewModelBase, IDisposable
{
    private const string DiagnosticsModuleId = "diagnostics";

    private readonly IThemeService _themeService;
    private readonly IUserSettingsService _userSettingsService;
    private readonly ILocalizationService _localizationService;
    private readonly IShellService _shellService;
    private readonly INavigationService _navigationService;
    private readonly IModuleCatalog _moduleCatalog;
    private readonly IAudioDeviceService _audioDeviceService;
    private readonly IGamepadInputService _gamepadInputService;
    private readonly ILogger<SettingsViewModel> _logger;
    private readonly DispatcherTimer? _gamepadPollTimer;
    private readonly Dictionary<string, Dictionary<string, string>> _draftTargetMappings = new(StringComparer.Ordinal);
    private bool _isSyncing;
    private bool _disposed;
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
        ILogger<SettingsViewModel> logger,
        IAudioDeviceService? audioDeviceService = null,
        IGamepadInputService? gamepadInputService = null)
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
        _audioDeviceService = audioDeviceService ?? new WinMmAudioDeviceService();
        _gamepadInputService = gamepadInputService ?? new XInputGamepadService();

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

        AvailableAudioDevices = _audioDeviceService.GetOutputDevices();
        AvailableAudioInputDevices = _audioDeviceService.GetInputDevices();
        AvailableControllerSlots = [0, 1, 2, 3];
        AvailableTargetDevices = TargetDeviceProfileCatalog.All;
        ControllerProfiles =
        [
            new XboxControllerViewModel(_localizationService, _gamepadInputService),
            new GenericGamepadViewModel(_localizationService, _gamepadInputService)
        ];

        foreach (ControllerProfileViewModelBase profile in ControllerProfiles)
        {
            profile.MappingsChanged += OnControllerMappingsChanged;
        }

        AvailableSourceControllers = BuildSourceControllerList();
        ApplyFromSettings(_userSettingsService.Current);

        _themeService.ThemeChanged += OnThemeChanged;
        _localizationService.LanguageChanged += OnLanguageChanged;

        if (Dispatcher.FromThread(Thread.CurrentThread) is not null)
        {
            _gamepadPollTimer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _gamepadPollTimer.Tick += OnGamepadPollTick;
        }
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("Settings_Title");

    public IReadOnlyList<ThemeOption> AvailableThemes { get; }

    public IReadOnlyList<LanguageOption> AvailableLanguages { get; }

    public IReadOnlyList<int> AvailableControllerSlots { get; }

    public IReadOnlyList<ControllerProfileViewModelBase> ControllerProfiles { get; }

    public IReadOnlyList<TargetDeviceProfile> AvailableTargetDevices { get; }

    [ObservableProperty]
    public partial IReadOnlyList<SourceControllerInfo> AvailableSourceControllers { get; set; } = [];

    [ObservableProperty]
    public partial SourceControllerInfo? SelectedSourceController { get; set; }

    [ObservableProperty]
    public partial TargetDeviceProfile? SelectedTargetDevice { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AudioOutputDeviceInfo> AvailableAudioDevices { get; set; } = [];

    [ObservableProperty]
    public partial string SelectedAudioDeviceId { get; set; } = IAudioDeviceService.DefaultDeviceId;

    [ObservableProperty]
    public partial IReadOnlyList<AudioInputDeviceInfo> AvailableAudioInputDevices { get; set; } = [];

    [ObservableProperty]
    public partial string SelectedAudioInputDeviceId { get; set; } = IAudioDeviceService.DefaultDeviceId;

    [ObservableProperty]
    public partial int AudioVolumePercent { get; set; } = 80;

    [ObservableProperty]
    public partial bool AudioMuted { get; set; }

    [ObservableProperty]
    public partial ControllerProfileViewModelBase? SelectedControllerProfile { get; set; }

    [ObservableProperty]
    public partial int SelectedControllerSlotIndex { get; set; }

    [ObservableProperty]
    public partial int ControllerDeadzonePercent { get; set; } = 12;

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

        PollGamepadOnce();
        _gamepadPollTimer?.Start();
    }

    public override void OnNavigatedFrom()
    {
        _gamepadPollTimer?.Stop();
    }

    public void PollGamepadOnce()
    {
        if (SelectedControllerProfile is not { } profile)
        {
            return;
        }

        GamepadState state = _gamepadInputService.GetState(
            SelectedControllerSlotIndex,
            Math.Clamp(ControllerDeadzonePercent, 0, 50) / 100.0);
        profile.UpdateFromState(state);
    }

    partial void OnSelectedAudioDeviceIdChanged(string value)
    {
        if (!_isSyncing)
        {
            ClearStatusFeedback();
            UpdateDraftState();
        }
    }

    partial void OnSelectedAudioInputDeviceIdChanged(string value)
    {
        if (!_isSyncing)
        {
            ClearStatusFeedback();
            UpdateDraftState();
        }
    }

    partial void OnAudioVolumePercentChanged(int value)
    {
        if (!_isSyncing)
        {
            ClearStatusFeedback();
            UpdateDraftState();
        }
    }

    partial void OnAudioMutedChanged(bool value)
    {
        if (!_isSyncing)
        {
            ClearStatusFeedback();
            UpdateDraftState();
        }
    }

    partial void OnSelectedSourceControllerChanged(SourceControllerInfo? value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        _isSyncing = true;
        try
        {
            SelectedControllerSlotIndex = value.SlotIndex;
            ControllerProfileViewModelBase nextProfile = ControllerProfiles.FirstOrDefault(
                p => string.Equals(p.ProfileId, value.ProfileId, StringComparison.OrdinalIgnoreCase))
                ?? ControllerProfiles[0];

            SelectedControllerProfile = nextProfile;
            TargetDeviceProfile target = SelectedTargetDevice ?? AvailableTargetDevices[0];
            nextProfile.LoadTargetProfile(target, _draftTargetMappings.GetValueOrDefault(target.Id));
        }
        finally
        {
            _isSyncing = false;
        }

        PollGamepadOnce();
        ClearStatusFeedback();
        UpdateDraftState();
    }

    partial void OnSelectedTargetDeviceChanged(TargetDeviceProfile? value)
    {
        if (_isSyncing || value is null)
        {
            return;
        }

        if (SelectedControllerProfile is { } profile)
        {
            profile.LoadTargetProfile(value, _draftTargetMappings.GetValueOrDefault(value.Id));
            PollGamepadOnce();
        }

        ClearStatusFeedback();
        UpdateDraftState();
    }

    partial void OnSelectedControllerProfileChanged(ControllerProfileViewModelBase? value)
    {
        if (!_isSyncing)
        {
            if (value is not null && SelectedTargetDevice is { } target)
            {
                value.LoadTargetProfile(target, _draftTargetMappings.GetValueOrDefault(target.Id));
                SyncSelectedSourceController(value.ProfileId, SelectedControllerSlotIndex);
            }

            PollGamepadOnce();
            ClearStatusFeedback();
            UpdateDraftState();
        }
    }

    partial void OnSelectedControllerSlotIndexChanged(int value)
    {
        if (!_isSyncing)
        {
            if (SelectedControllerProfile is { } profile)
            {
                SyncSelectedSourceController(profile.ProfileId, value);
            }

            PollGamepadOnce();
            ClearStatusFeedback();
            UpdateDraftState();
        }
    }

    [RelayCommand]
    private void RefreshSourceControllers()
    {
        string? currentId = SelectedSourceController?.Id;
        AvailableSourceControllers = BuildSourceControllerList();
        if (currentId is not null)
        {
            _isSyncing = true;
            try
            {
                SelectedSourceController = AvailableSourceControllers.FirstOrDefault(
                    c => string.Equals(c.Id, currentId, StringComparison.OrdinalIgnoreCase))
                    ?? AvailableSourceControllers[0];
            }
            finally
            {
                _isSyncing = false;
            }
        }

        PollGamepadOnce();
    }

    partial void OnControllerDeadzonePercentChanged(int value)
    {
        if (!_isSyncing)
        {
            PollGamepadOnce();
            ClearStatusFeedback();
            UpdateDraftState();
        }
    }

    [RelayCommand]
    private void RefreshAudioDevices()
    {
        AvailableAudioDevices = _audioDeviceService.GetOutputDevices();
        if (!AvailableAudioDevices.Any(d => string.Equals(d.Id, SelectedAudioDeviceId, StringComparison.Ordinal)))
        {
            SelectedAudioDeviceId = IAudioDeviceService.DefaultDeviceId;
        }

        AvailableAudioInputDevices = _audioDeviceService.GetInputDevices();
        if (!AvailableAudioInputDevices.Any(d => string.Equals(d.Id, SelectedAudioInputDeviceId, StringComparison.Ordinal)))
        {
            SelectedAudioInputDeviceId = IAudioDeviceService.DefaultDeviceId;
        }
    }

    [RelayCommand]
    private Task PlayAudioTestToneAsync(CancellationToken cancellationToken)
    {
        int effectiveVolume = AudioMuted ? 0 : Math.Clamp(AudioVolumePercent, 0, 100);
        return _audioDeviceService.PlayTestToneAsync(SelectedAudioDeviceId, effectiveVolume, cancellationToken);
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
        string audioDeviceId = string.IsNullOrWhiteSpace(SelectedAudioDeviceId)
            ? IAudioDeviceService.DefaultDeviceId
            : SelectedAudioDeviceId;
        string audioInputDeviceId = string.IsNullOrWhiteSpace(SelectedAudioInputDeviceId)
            ? IAudioDeviceService.DefaultDeviceId
            : SelectedAudioInputDeviceId;
        int audioVolume = Math.Clamp(AudioVolumePercent, 0, 100);
        bool audioMuted = AudioMuted;
        string controllerProfileId = SelectedControllerProfile?.ProfileId ?? XboxControllerViewModel.Id;
        int controllerSlot = Math.Clamp(SelectedControllerSlotIndex, 0, IGamepadInputService.MaxSlots - 1);
        int controllerDeadzone = Math.Clamp(ControllerDeadzonePercent, 0, 50);
        string controllerTargetProfileId = SelectedTargetDevice?.Id ?? TargetDeviceProfileCatalog.DefaultTargetId;
        Dictionary<string, string> controllerMappings = SelectedControllerProfile?.ExportMappings()
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        Dictionary<string, Dictionary<string, string>> controllerTargetMappings = BuildPersistedTargetMappings();

        UserSettings updated = await _userSettingsService.UpdateAsync(
            current => current with
            {
                Theme = theme,
                ShowStatusBar = showStatusBar,
                ConfirmBeforeExit = confirmBeforeExit,
                MinimizeToTray = minimizeToTray,
                AutoSaveIntervalSeconds = autoSaveIntervalSeconds,
                Language = language,
                AudioDeviceId = audioDeviceId,
                AudioInputDeviceId = audioInputDeviceId,
                AudioVolumePercent = audioVolume,
                AudioMuted = audioMuted,
                ControllerProfileId = controllerProfileId,
                ControllerSlotIndex = controllerSlot,
                ControllerDeadzonePercent = controllerDeadzone,
                ControllerTargetProfileId = controllerTargetProfileId,
                ControllerMappings = controllerMappings,
                ControllerTargetMappings = controllerTargetMappings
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
            SelectedAudioDeviceId = string.IsNullOrWhiteSpace(settings.AudioDeviceId)
                ? IAudioDeviceService.DefaultDeviceId
                : settings.AudioDeviceId;
            SelectedAudioInputDeviceId = string.IsNullOrWhiteSpace(settings.AudioInputDeviceId)
                ? IAudioDeviceService.DefaultDeviceId
                : settings.AudioInputDeviceId;
            AudioVolumePercent = Math.Clamp(settings.AudioVolumePercent, 0, 100);
            AudioMuted = settings.AudioMuted;
            SelectedControllerSlotIndex = Math.Clamp(settings.ControllerSlotIndex, 0, IGamepadInputService.MaxSlots - 1);
            ControllerDeadzonePercent = Math.Clamp(settings.ControllerDeadzonePercent, 0, 50);
            SelectedControllerProfile = ControllerProfiles.FirstOrDefault(
                p => string.Equals(p.ProfileId, settings.ControllerProfileId, StringComparison.OrdinalIgnoreCase))
                ?? ControllerProfiles[0];
            SelectedTargetDevice = TargetDeviceProfileCatalog.FindOrDefault(settings.ControllerTargetProfileId);

            _draftTargetMappings.Clear();
            foreach ((string targetId, Dictionary<string, string> map) in settings.ControllerTargetMappings)
            {
                _draftTargetMappings[targetId] = new Dictionary<string, string>(map, StringComparer.Ordinal);
            }

            if (!_draftTargetMappings.ContainsKey(SelectedTargetDevice.Id) && settings.ControllerMappings.Count > 0)
            {
                _draftTargetMappings[SelectedTargetDevice.Id] = new Dictionary<string, string>(settings.ControllerMappings, StringComparer.Ordinal);
            }

            SelectedControllerProfile.LoadTargetProfile(
                SelectedTargetDevice,
                _draftTargetMappings.GetValueOrDefault(SelectedTargetDevice.Id));

            AvailableSourceControllers = BuildSourceControllerList();
            SyncSelectedSourceController(SelectedControllerProfile.ProfileId, SelectedControllerSlotIndex);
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
        string currentProfileId = SelectedControllerProfile?.ProfileId ?? XboxControllerViewModel.Id;
        string currentTargetId = SelectedTargetDevice?.Id ?? TargetDeviceProfileCatalog.DefaultTargetId;
        bool mappingsDirty = !TargetMappingsMatchSaved(saved);

        HasUnsavedChanges =
            SelectedTheme != saved.Theme
            || ShowStatusBar != saved.ShowStatusBar
            || ConfirmBeforeExit != saved.ConfirmBeforeExit
            || MinimizeToTray != saved.MinimizeToTray
            || AutoSaveIntervalSeconds != saved.AutoSaveIntervalSeconds
            || !string.Equals(SelectedLanguage, saved.Language, StringComparison.Ordinal)
            || !string.Equals(SelectedAudioDeviceId, saved.AudioDeviceId, StringComparison.Ordinal)
            || !string.Equals(SelectedAudioInputDeviceId, saved.AudioInputDeviceId, StringComparison.Ordinal)
            || AudioVolumePercent != saved.AudioVolumePercent
            || AudioMuted != saved.AudioMuted
            || !string.Equals(currentProfileId, saved.ControllerProfileId, StringComparison.OrdinalIgnoreCase)
            || SelectedControllerSlotIndex != saved.ControllerSlotIndex
            || ControllerDeadzonePercent != saved.ControllerDeadzonePercent
            || !string.Equals(currentTargetId, saved.ControllerTargetProfileId, StringComparison.OrdinalIgnoreCase)
            || mappingsDirty;
    }

    private List<SourceControllerInfo> BuildSourceControllerList()
    {
        HashSet<int> connectedSlots = [.. _gamepadInputService.GetConnectedSlots()];
        string connectedTag = _localizationService.GetString("Settings_ControllerSourceConnectedTag");
        List<SourceControllerInfo> list = [];

        for (int slot = 0; slot < IGamepadInputService.MaxSlots; slot++)
        {
            bool connected = connectedSlots.Contains(slot);
            string suffix = connected ? $" ({connectedTag})" : string.Empty;
            list.Add(new SourceControllerInfo(
                Id: $"{XboxControllerViewModel.Id}-{slot}",
                ProfileId: XboxControllerViewModel.Id,
                SlotIndex: slot,
                DisplayName: $"Xbox Controller — Slot {slot + 1}{suffix}",
                IsConnected: connected));
        }

        for (int slot = 0; slot < 2; slot++)
        {
            bool connected = connectedSlots.Contains(slot);
            string suffix = connected ? $" ({connectedTag})" : string.Empty;
            list.Add(new SourceControllerInfo(
                Id: $"{GenericGamepadViewModel.Id}-{slot}",
                ProfileId: GenericGamepadViewModel.Id,
                SlotIndex: slot,
                DisplayName: $"Generic XInput / Retro Gamepad — Slot {slot + 1}{suffix}",
                IsConnected: connected));
        }

        return list;
    }

    private void SyncSelectedSourceController(string profileId, int slotIndex)
    {
        string targetId = $"{profileId}-{slotIndex}";
        SelectedSourceController = AvailableSourceControllers.FirstOrDefault(
            c => string.Equals(c.Id, targetId, StringComparison.OrdinalIgnoreCase))
            ?? AvailableSourceControllers.FirstOrDefault(
                c => string.Equals(c.ProfileId, profileId, StringComparison.OrdinalIgnoreCase))
            ?? (AvailableSourceControllers.Count > 0 ? AvailableSourceControllers[0] : null);
    }

    private Dictionary<string, Dictionary<string, string>> BuildPersistedTargetMappings()
    {
        Dictionary<string, Dictionary<string, string>> result = new(StringComparer.Ordinal);
        foreach ((string targetId, Dictionary<string, string> map) in _draftTargetMappings)
        {
            result[targetId] = new Dictionary<string, string>(map, StringComparer.Ordinal);
        }

        if (SelectedControllerProfile is { } profile && SelectedTargetDevice is { } target)
        {
            result[target.Id] = profile.ExportMappings();
        }

        return result;
    }

    private bool TargetMappingsMatchSaved(UserSettings saved)
    {
        if (SelectedControllerProfile is { } profile && SelectedTargetDevice is { } activeTarget)
        {
            Dictionary<string, string>? savedActive = saved.ControllerTargetMappings.GetValueOrDefault(activeTarget.Id);
            if (savedActive is null && string.Equals(activeTarget.Id, saved.ControllerTargetProfileId, StringComparison.OrdinalIgnoreCase))
            {
                savedActive = saved.ControllerMappings;
            }

            foreach (ControllerMappingItem item in profile.Mappings)
            {
                string expected = savedActive is not null
                    && savedActive.TryGetValue(item.ActionKey, out string? v)
                    && !string.IsNullOrWhiteSpace(v)
                    ? v
                    : item.DefaultBinding;
                if (!string.Equals(item.BoundInput, expected, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        foreach ((string targetId, Dictionary<string, string> draftMap) in _draftTargetMappings)
        {
            if (SelectedTargetDevice is not null && string.Equals(targetId, SelectedTargetDevice.Id, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            TargetDeviceProfile targetDef = TargetDeviceProfileCatalog.FindOrDefault(targetId);
            Dictionary<string, string>? savedMap = saved.ControllerTargetMappings.GetValueOrDefault(targetId);
            foreach (TargetControlDefinition control in targetDef.Controls)
            {
                string draftVal = draftMap.TryGetValue(control.ActionKey, out string? dv) && !string.IsNullOrWhiteSpace(dv)
                    ? dv
                    : control.DefaultBinding;
                string savedVal = savedMap is not null && savedMap.TryGetValue(control.ActionKey, out string? sv) && !string.IsNullOrWhiteSpace(sv)
                    ? sv
                    : control.DefaultBinding;
                if (!string.Equals(draftVal, savedVal, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private void OnControllerMappingsChanged(object? sender, EventArgs e)
    {
        if (!_isSyncing)
        {
            if (SelectedControllerProfile is { } profile && SelectedTargetDevice is { } target)
            {
                _draftTargetMappings[target.Id] = profile.ExportMappings();
            }

            ClearStatusFeedback();
            UpdateDraftState();
        }
    }

    private void OnGamepadPollTick(object? sender, EventArgs e)
    {
        PollGamepadOnce();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _gamepadPollTimer?.Stop();
        _themeService.ThemeChanged -= OnThemeChanged;
        _localizationService.LanguageChanged -= OnLanguageChanged;
        foreach (ControllerProfileViewModelBase profile in ControllerProfiles)
        {
            profile.MappingsChanged -= OnControllerMappingsChanged;
        }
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
