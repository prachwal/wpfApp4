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
    public const double MinAudioDb = -60.0;
    private const int MaxDbHistorySamples = 60;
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
    private readonly Dispatcher? _uiDispatcher;
    private readonly SynchronizationContext? _syncContext;
    private readonly DispatcherTimer? _gamepadPollTimer;
    private readonly Dictionary<string, Dictionary<string, string>> _draftTargetMappings = new(StringComparer.Ordinal);
    private readonly MonitorPcmRing _monitorRing = new();
    private readonly List<double> _audioInputDbHistoryBuffer = new(MaxDbHistorySamples);
    private WinMmPcmRecorder? _inputTestRecorder;
    private WinMmPcmPlayer? _inputMonitorPlayer;
    private volatile bool _monitorEnabled;
    private int _smoothedInputLevel;
    private double _smoothedInputDb = MinAudioDb;
    private double _peakInputDb = MinAudioDb;
    private bool _isSyncing;
    private bool _hasExplicitGlobalPortAssignments;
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
        _uiDispatcher = Dispatcher.FromThread(Thread.CurrentThread);
        _syncContext = SynchronizationContext.Current;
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
        AvailableOutputChannels =
        [
            new AudioOption<AudioOutputChannelMode>(AudioOutputChannelMode.Both, _localizationService.GetString("Settings_AudioOutputChannel_Both")),
            new AudioOption<AudioOutputChannelMode>(AudioOutputChannelMode.Left, _localizationService.GetString("Settings_AudioOutputChannel_Left")),
            new AudioOption<AudioOutputChannelMode>(AudioOutputChannelMode.Right, _localizationService.GetString("Settings_AudioOutputChannel_Right"))
        ];
        AvailableInputSources =
        [
            new AudioOption<AudioInputSource>(AudioInputSource.HostInput, _localizationService.GetString("Settings_AudioInputSource_HostInput")),
            new AudioOption<AudioInputSource>(AudioInputSource.OutputLoopback, _localizationService.GetString("Settings_AudioInputSource_OutputLoopback")),
            new AudioOption<AudioInputSource>(AudioInputSource.Combined, _localizationService.GetString("Settings_AudioInputSource_Combined"))
        ];
        AvailableInputChannels =
        [
            new AudioOption<AudioInputChannelMode>(AudioInputChannelMode.MonoMix, _localizationService.GetString("Settings_AudioInputChannel_MonoMix")),
            new AudioOption<AudioInputChannelMode>(AudioInputChannelMode.LeftOnly, _localizationService.GetString("Settings_AudioInputChannel_LeftOnly")),
            new AudioOption<AudioInputChannelMode>(AudioInputChannelMode.RightOnly, _localizationService.GetString("Settings_AudioInputChannel_RightOnly"))
        ];
        AvailableOutputSampleRates =
        [
            new AudioOption<int>(22_050, "22050 Hz"),
            new AudioOption<int>(44_100, "44100 Hz"),
            new AudioOption<int>(48_000, "48000 Hz")
        ];
        AvailableOutputBuffers =
        [
            new AudioOption<int>(10, "10 ms"),
            new AudioOption<int>(20, "20 ms"),
            new AudioOption<int>(40, "40 ms")
        ];
        AvailableInputSampleRates =
        [
            new AudioOption<int>(11_025, "11025 Hz"),
            new AudioOption<int>(22_050, "22050 Hz"),
            new AudioOption<int>(44_100, "44100 Hz"),
            new AudioOption<int>(48_000, "48000 Hz")
        ];
        AvailableInputBitDepths =
        [
            new AudioOption<int>(8, _localizationService.GetString("Settings_AudioInputBits_8")),
            new AudioOption<int>(16, _localizationService.GetString("Settings_AudioInputBits_16"))
        ];
        AvailableControllerSlots = [0, 1, 2, 3];
        AvailablePortSlots = BuildPortSlotOptions();
        PortAssignments =
        [
            .. Enumerable.Range(1, IGamepadInputService.MaxSlots)
                .Select(port => new ControllerPortAssignmentRow(
                    port,
                    _localizationService.Format("Settings_ControllerPortFormat", port),
                    AvailablePortSlots,
                    OnPortAssignmentChanged))
        ];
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
        AudioInputPeakDbText = FormatPeakDbText(MinAudioDb);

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

    public IReadOnlyList<AudioOption<AudioOutputChannelMode>> AvailableOutputChannels { get; }

    public IReadOnlyList<AudioOption<AudioInputSource>> AvailableInputSources { get; }

    public IReadOnlyList<AudioOption<AudioInputChannelMode>> AvailableInputChannels { get; }

    public IReadOnlyList<AudioOption<int>> AvailableOutputSampleRates { get; }

    public IReadOnlyList<AudioOption<int>> AvailableOutputBuffers { get; }

    public IReadOnlyList<AudioOption<int>> AvailableInputSampleRates { get; }

    public IReadOnlyList<AudioOption<int>> AvailableInputBitDepths { get; }

    public IReadOnlyList<int> AvailableControllerSlots { get; }

    public IReadOnlyList<ControllerSlotOption> AvailablePortSlots { get; }

    public IReadOnlyList<ControllerPortAssignmentRow> PortAssignments { get; }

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
    public partial AudioOutputChannelMode SelectedAudioOutputChannelMode { get; set; } = AudioOutputChannelMode.Both;

    [ObservableProperty]
    public partial AudioInputSource SelectedAudioInputSource { get; set; } = AudioInputSource.HostInput;

    [ObservableProperty]
    public partial AudioInputChannelMode SelectedAudioInputChannelMode { get; set; } = AudioInputChannelMode.MonoMix;

    [ObservableProperty]
    public partial int AudioInputVolumePercent { get; set; } = 100;

    [ObservableProperty]
    public partial int SelectedAudioOutputSampleRate { get; set; } = 44_100;

    [ObservableProperty]
    public partial int SelectedAudioOutputBufferMs { get; set; } = 20;

    [ObservableProperty]
    public partial int SelectedAudioInputSampleRate { get; set; } = 44_100;

    [ObservableProperty]
    public partial int SelectedAudioInputBitsPerSample { get; set; } = 16;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AudioInputTestButtonText))]
    public partial bool IsAudioInputTesting { get; set; }

    [ObservableProperty]
    public partial int AudioInputLevelPercent { get; set; }

    [ObservableProperty]
    public partial double AudioInputLevelDb { get; set; } = MinAudioDb;

    [ObservableProperty]
    public partial double AudioInputPeakDb { get; set; } = MinAudioDb;

    [ObservableProperty]
    public partial string AudioInputLevelDbText { get; set; } = "-∞ dB";

    [ObservableProperty]
    public partial string AudioInputPeakDbText { get; set; } = "Peak: -∞ dB";

    [ObservableProperty]
    public partial IReadOnlyList<double> AudioInputDbHistory { get; set; } = [];

    [ObservableProperty]
    public partial string AudioInputActiveSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool AudioInputMonitorEnabled { get; set; }

    public string AudioInputTestButtonText => _localizationService.GetString(
        IsAudioInputTesting ? "Settings_AudioInputTestStopButton" : "Settings_AudioInputTestStartButton");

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
        StopAudioInputTest();
        if (CanSave)
        {
            _ = SaveAsync(CancellationToken.None);
        }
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

    partial void OnSelectedAudioDeviceIdChanged(string value) => OnDraftAudioSettingChanged();

    partial void OnAvailableAudioInputDevicesChanged(IReadOnlyList<AudioInputDeviceInfo> value) => UpdateAudioInputActiveSummary();

    partial void OnSelectedAudioInputDeviceIdChanged(string value)
    {
        UpdateAudioInputActiveSummary();
        OnDraftAudioSettingChanged();
    }

    partial void OnAudioVolumePercentChanged(int value) => OnDraftAudioSettingChanged();

    partial void OnAudioMutedChanged(bool value) => OnDraftAudioSettingChanged();

    partial void OnSelectedAudioOutputChannelModeChanged(AudioOutputChannelMode value) => OnDraftAudioSettingChanged();

    partial void OnSelectedAudioInputSourceChanged(AudioInputSource value) => OnDraftAudioSettingChanged(affectsLiveTester: false);

    partial void OnSelectedAudioInputChannelModeChanged(AudioInputChannelMode value)
    {
        UpdateAudioInputActiveSummary();
        OnDraftAudioSettingChanged();
    }

    partial void OnAudioInputVolumePercentChanged(int value) => OnDraftAudioSettingChanged();

    partial void OnSelectedAudioOutputSampleRateChanged(int value) => OnDraftAudioSettingChanged(affectsLiveTester: false);

    partial void OnSelectedAudioOutputBufferMsChanged(int value) => OnDraftAudioSettingChanged();

    partial void OnSelectedAudioInputSampleRateChanged(int value)
    {
        UpdateAudioInputActiveSummary();
        OnDraftAudioSettingChanged();
    }

    partial void OnSelectedAudioInputBitsPerSampleChanged(int value)
    {
        UpdateAudioInputActiveSummary();
        OnDraftAudioSettingChanged();
    }

    partial void OnAudioInputMonitorEnabledChanged(bool value)
    {
        _monitorEnabled = value;
        if (IsAudioInputTesting)
        {
            SyncAudioInputTestDevices();
        }
    }

    private void OnDraftAudioSettingChanged(bool affectsLiveTester = true)
    {
        if (_isSyncing)
        {
            return;
        }

        ClearStatusFeedback();
        UpdateDraftState();
        if (affectsLiveTester && IsAudioInputTesting)
        {
            SyncAudioInputTestDevices();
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
            if (!_hasExplicitGlobalPortAssignments && PortAssignments.Count > 0)
            {
                PortAssignments[0].SelectedSlotIndex = Math.Clamp(value.SlotIndex, 0, IGamepadInputService.MaxSlots - 1);
            }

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
            if (!_hasExplicitGlobalPortAssignments && PortAssignments.Count > 0)
            {
                _isSyncing = true;
                try
                {
                    PortAssignments[0].SelectedSlotIndex = Math.Clamp(value, 0, IGamepadInputService.MaxSlots - 1);
                }
                finally
                {
                    _isSyncing = false;
                }
            }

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
        return _audioDeviceService.PlayTestToneAsync(
            SelectedAudioDeviceId,
            effectiveVolume,
            SelectedAudioOutputChannelMode,
            SelectedAudioOutputSampleRate,
            cancellationToken);
    }

    [RelayCommand]
    private void ToggleAudioInputTest()
    {
        if (IsAudioInputTesting)
        {
            StopAudioInputTest();
        }
        else
        {
            StartAudioInputTest();
        }
    }

    private void StartAudioInputTest()
    {
        if (_disposed)
        {
            return;
        }

        StopAudioInputTest();
        _smoothedInputLevel = 0;
        _smoothedInputDb = MinAudioDb;
        _peakInputDb = MinAudioDb;
        _audioInputDbHistoryBuffer.Clear();
        for (int i = 0; i < MaxDbHistorySamples; i++)
        {
            _audioInputDbHistoryBuffer.Add(MinAudioDb);
        }

        AudioInputDbHistory = [.. _audioInputDbHistoryBuffer];
        _monitorRing.Clear();
        _monitorEnabled = AudioInputMonitorEnabled;
        _inputTestRecorder = new WinMmPcmRecorder(
            OnInputTestSamples,
            SelectedAudioInputSampleRate,
            "Settings-AudioInTest");
        _inputMonitorPlayer = new WinMmPcmPlayer(
            ReadMonitorSamples,
            SelectedAudioInputSampleRate,
            "Settings-AudioMonitor");

        IsAudioInputTesting = true;
        SyncAudioInputTestDevices();
        _inputTestRecorder.Start();
    }

    private void StopAudioInputTest()
    {
        IsAudioInputTesting = false;
        _smoothedInputLevel = 0;
        _smoothedInputDb = MinAudioDb;
        _peakInputDb = MinAudioDb;
        _audioInputDbHistoryBuffer.Clear();
        AudioInputLevelPercent = 0;
        AudioInputLevelDb = MinAudioDb;
        AudioInputPeakDb = MinAudioDb;
        AudioInputLevelDbText = FormatDbText(MinAudioDb);
        AudioInputPeakDbText = FormatPeakDbText(MinAudioDb);
        AudioInputDbHistory = [];

        WinMmPcmRecorder? recorder = _inputTestRecorder;
        _inputTestRecorder = null;
        recorder?.Dispose();

        WinMmPcmPlayer? monitor = _inputMonitorPlayer;
        _inputMonitorPlayer = null;
        monitor?.Dispose();

        _monitorRing.Clear();
    }

    private void SyncAudioInputTestDevices()
    {
        _inputTestRecorder?.UpdateSettings(
            SelectedAudioInputDeviceId,
            SelectedAudioInputChannelMode,
            AudioInputVolumePercent,
            SelectedAudioInputSampleRate,
            SelectedAudioInputBitsPerSample);
        _inputMonitorPlayer?.UpdateSettings(
            SelectedAudioDeviceId,
            AudioVolumePercent,
            AudioMuted,
            SelectedAudioOutputChannelMode,
            SelectedAudioInputSampleRate,
            SelectedAudioOutputBufferMs);

        if (!IsAudioInputTesting || _inputMonitorPlayer is null)
        {
            return;
        }

        if (AudioInputMonitorEnabled)
        {
            _inputMonitorPlayer.Start();
        }
        else
        {
            _inputMonitorPlayer.Stop();
            _monitorRing.Clear();
        }
    }

    private void OnInputTestSamples(ReadOnlySpan<short> samples)
    {
        if (!IsAudioInputTesting || _disposed)
        {
            return;
        }

        int maxAbs = 0;
        foreach (short sample in samples)
        {
            int abs = sample == short.MinValue ? short.MaxValue : Math.Abs((int)sample);
            if (abs > maxAbs)
            {
                maxAbs = abs;
            }
        }

        int rawPercent = (int)Math.Clamp(Math.Round(maxAbs * 100.0 / short.MaxValue), 0, 100);
        int smoothed = rawPercent >= _smoothedInputLevel
            ? rawPercent
            : (int)((_smoothedInputLevel * 0.7) + (rawPercent * 0.3));
        _smoothedInputLevel = smoothed;

        double db = AmplitudeToDb((short)Math.Min(maxAbs, short.MaxValue));
        double smoothedDb = db >= _smoothedInputDb
            ? db
            : Math.Clamp((_smoothedInputDb * 0.7) + (db * 0.3), MinAudioDb, 0.0);
        _smoothedInputDb = smoothedDb;

        double peakDb = db >= _peakInputDb
            ? db
            : Math.Max(smoothedDb, Math.Max(MinAudioDb, _peakInputDb - 0.5));
        _peakInputDb = peakDb;

        PostAudioInputMetrics(smoothed, db, smoothedDb, peakDb);

        if (_monitorEnabled)
        {
            _monitorRing.Write(samples);
        }
    }

    internal static double AmplitudeToDb(short peakSample) =>
        peakSample <= 0
            ? MinAudioDb
            : Math.Clamp(20.0 * Math.Log10(peakSample / 32768.0), MinAudioDb, 0.0);

    private static string FormatDbText(double db) =>
        db <= -59.5 ? "-∞ dB" : $"{db:F1} dB";

    private string FormatPeakDbText(double peakDb) =>
        _localizationService.Format("Settings_AudioInputPeakFormat", FormatDbText(peakDb));

    private void UpdateAudioInputActiveSummary()
    {
        string? deviceName = null;
        if (AvailableAudioInputDevices is { Count: > 0 } devices)
        {
            for (int i = 0; i < devices.Count; i++)
            {
                if (string.Equals(devices[i].Id, SelectedAudioInputDeviceId, StringComparison.Ordinal))
                {
                    deviceName = devices[i].Name;
                    break;
                }
            }

            deviceName ??= devices[0].Name;
        }

        deviceName ??= SelectedAudioInputDeviceId;

        string? channelLabel = null;
        if (AvailableInputChannels is { Count: > 0 } channels)
        {
            for (int i = 0; i < channels.Count; i++)
            {
                if (channels[i].Value == SelectedAudioInputChannelMode)
                {
                    channelLabel = channels[i].Label;
                    break;
                }
            }
        }

        channelLabel ??= SelectedAudioInputChannelMode.ToString();

        AudioInputActiveSummary =
            $"{deviceName} • {channelLabel} • {SelectedAudioInputSampleRate} Hz • {SelectedAudioInputBitsPerSample}-bit";
    }

    private int ReadMonitorSamples(Span<short> destination) => _monitorRing.Read(destination);

    private void PostAudioInputMetrics(int level, double sampleDb, double smoothedDb, double peakDb)
    {
        if (_disposed)
        {
            return;
        }

        void ApplyMetrics()
        {
            if (_disposed || !IsAudioInputTesting)
            {
                return;
            }

            AudioInputLevelPercent = level;
            AudioInputLevelDb = smoothedDb;
            AudioInputPeakDb = peakDb;
            AudioInputLevelDbText = FormatDbText(smoothedDb);
            AudioInputPeakDbText = FormatPeakDbText(peakDb);

            if (_audioInputDbHistoryBuffer.Count >= MaxDbHistorySamples)
            {
                _audioInputDbHistoryBuffer.RemoveAt(0);
            }

            _audioInputDbHistoryBuffer.Add(sampleDb);
            AudioInputDbHistory = [.. _audioInputDbHistoryBuffer];
        }

        if (_uiDispatcher is not null)
        {
            _ = _uiDispatcher.BeginInvoke(ApplyMetrics);
        }
        else if (_syncContext is not null)
        {
            _syncContext.Post(_ => ApplyMetrics(), null);
        }
        else
        {
            ApplyMetrics();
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
        string audioDeviceId = string.IsNullOrWhiteSpace(SelectedAudioDeviceId)
            ? IAudioDeviceService.DefaultDeviceId
            : SelectedAudioDeviceId;
        string audioInputDeviceId = string.IsNullOrWhiteSpace(SelectedAudioInputDeviceId)
            ? IAudioDeviceService.DefaultDeviceId
            : SelectedAudioInputDeviceId;
        int audioVolume = Math.Clamp(AudioVolumePercent, 0, 100);
        bool audioMuted = AudioMuted;
        AudioOutputChannelMode audioOutputChannelMode = SelectedAudioOutputChannelMode;
        AudioInputSource audioInputSource = SelectedAudioInputSource;
        AudioInputChannelMode audioInputChannelMode = SelectedAudioInputChannelMode;
        int audioInputVolume = Math.Clamp(AudioInputVolumePercent, 0, 200);
        int audioOutputSampleRate = SelectedAudioOutputSampleRate is 22_050 or 44_100 or 48_000
            ? SelectedAudioOutputSampleRate
            : 44_100;
        int audioOutputBufferMs = SelectedAudioOutputBufferMs is 10 or 20 or 40
            ? SelectedAudioOutputBufferMs
            : 20;
        int audioInputSampleRate = SelectedAudioInputSampleRate is 11_025 or 22_050 or 44_100 or 48_000
            ? SelectedAudioInputSampleRate
            : 44_100;
        int audioInputBitsPerSample = SelectedAudioInputBitsPerSample == 8 ? 8 : 16;
        string controllerProfileId = SelectedControllerProfile?.ProfileId ?? XboxControllerViewModel.Id;
        int controllerSlot = Math.Clamp(SelectedControllerSlotIndex, 0, IGamepadInputService.MaxSlots - 1);
        int controllerDeadzone = Math.Clamp(ControllerDeadzonePercent, 0, 50);
        string controllerTargetProfileId = SelectedTargetDevice?.Id ?? TargetDeviceProfileCatalog.DefaultTargetId;
        Dictionary<string, string> controllerMappings = SelectedControllerProfile?.ExportMappings()
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        Dictionary<string, Dictionary<string, string>> controllerTargetMappings = BuildPersistedTargetMappings();
        bool writeGlobalPortAssignments = _hasExplicitGlobalPortAssignments;
        int[] selectedPortSlots = [.. PortAssignments.Select(r => r.SelectedSlotIndex)];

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
                AudioOutputChannelMode = audioOutputChannelMode,
                AudioInputSource = audioInputSource,
                AudioInputChannelMode = audioInputChannelMode,
                AudioInputVolumePercent = audioInputVolume,
                AudioOutputSampleRate = audioOutputSampleRate,
                AudioOutputBufferMs = audioOutputBufferMs,
                AudioInputSampleRate = audioInputSampleRate,
                AudioInputBitsPerSample = audioInputBitsPerSample,
                ControllerProfileId = controllerProfileId,
                ControllerSlotIndex = controllerSlot,
                ControllerDeadzonePercent = controllerDeadzone,
                ControllerTargetProfileId = controllerTargetProfileId,
                ControllerMappings = controllerMappings,
                ControllerTargetMappings = controllerTargetMappings,
                ControllerPortAssignments = BuildPersistedPortAssignments(
                    current.ControllerPortAssignments,
                    writeGlobalPortAssignments,
                    selectedPortSlots)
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

        foreach (AudioOption<AudioOutputChannelMode> option in AvailableOutputChannels)
        {
            option.Label = _localizationService.GetString(option.Value switch
            {
                AudioOutputChannelMode.Left => "Settings_AudioOutputChannel_Left",
                AudioOutputChannelMode.Right => "Settings_AudioOutputChannel_Right",
                _ => "Settings_AudioOutputChannel_Both"
            });
        }

        foreach (AudioOption<AudioInputSource> option in AvailableInputSources)
        {
            option.Label = _localizationService.GetString(option.Value switch
            {
                AudioInputSource.OutputLoopback => "Settings_AudioInputSource_OutputLoopback",
                AudioInputSource.Combined => "Settings_AudioInputSource_Combined",
                _ => "Settings_AudioInputSource_HostInput"
            });
        }

        foreach (AudioOption<AudioInputChannelMode> option in AvailableInputChannels)
        {
            option.Label = _localizationService.GetString(option.Value switch
            {
                AudioInputChannelMode.LeftOnly => "Settings_AudioInputChannel_LeftOnly",
                AudioInputChannelMode.RightOnly => "Settings_AudioInputChannel_RightOnly",
                _ => "Settings_AudioInputChannel_MonoMix"
            });
        }

        foreach (AudioOption<int> option in AvailableInputBitDepths)
        {
            option.Label = _localizationService.GetString(option.Value == 8
                ? "Settings_AudioInputBits_8"
                : "Settings_AudioInputBits_16");
        }

        foreach (ControllerSlotOption slotOption in AvailablePortSlots)
        {
            slotOption.Label = FormatPortSlotLabel(slotOption.SlotIndex);
        }

        foreach (ControllerPortAssignmentRow row in PortAssignments)
        {
            row.PortLabel = _localizationService.Format("Settings_ControllerPortFormat", row.Port);
        }

        OnPropertyChanged(nameof(AudioInputTestButtonText));
        AudioInputPeakDbText = FormatPeakDbText(AudioInputPeakDb);
        UpdateAudioInputActiveSummary();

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
            SelectedAudioOutputChannelMode = settings.AudioOutputChannelMode;
            SelectedAudioInputSource = settings.AudioInputSource;
            SelectedAudioInputChannelMode = settings.AudioInputChannelMode;
            AudioInputVolumePercent = Math.Clamp(settings.AudioInputVolumePercent, 0, 200);
            SelectedAudioOutputSampleRate = settings.AudioOutputSampleRate is 22_050 or 44_100 or 48_000
                ? settings.AudioOutputSampleRate
                : 44_100;
            SelectedAudioOutputBufferMs = settings.AudioOutputBufferMs is 10 or 20 or 40
                ? settings.AudioOutputBufferMs
                : 20;
            SelectedAudioInputSampleRate = settings.AudioInputSampleRate is 11_025 or 22_050 or 44_100 or 48_000
                ? settings.AudioInputSampleRate
                : 44_100;
            SelectedAudioInputBitsPerSample = settings.AudioInputBitsPerSample == 8 ? 8 : 16;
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

            List<GamepadPortAssignment>? globalAssignments = settings.ControllerPortAssignments?.GetValueOrDefault(GamepadBindingEvaluator.GlobalAssignmentKey);
            _hasExplicitGlobalPortAssignments = globalAssignments is not null;
            foreach (ControllerPortAssignmentRow row in PortAssignments)
            {
                int? explicitSlot = globalAssignments?.FirstOrDefault(a => a.Port == row.Port)?.SlotIndex;
                int rawSlot = explicitSlot ?? (row.Port == 1 ? SelectedControllerSlotIndex : -1);
                row.SelectedSlotIndex = rawSlot < 0 ? -1 : Math.Clamp(rawSlot, 0, IGamepadInputService.MaxSlots - 1);
            }

            AvailableSourceControllers = BuildSourceControllerList();
            SyncSelectedSourceController(SelectedControllerProfile.ProfileId, SelectedControllerSlotIndex);
        }
        finally
        {
            _isSyncing = false;
        }

        UpdateAudioInputActiveSummary();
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
        bool portAssignmentsDirty = !PortAssignmentsMatchSaved(saved);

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
            || SelectedAudioOutputChannelMode != saved.AudioOutputChannelMode
            || SelectedAudioInputSource != saved.AudioInputSource
            || SelectedAudioInputChannelMode != saved.AudioInputChannelMode
            || AudioInputVolumePercent != saved.AudioInputVolumePercent
            || SelectedAudioOutputSampleRate != saved.AudioOutputSampleRate
            || SelectedAudioOutputBufferMs != saved.AudioOutputBufferMs
            || SelectedAudioInputSampleRate != saved.AudioInputSampleRate
            || SelectedAudioInputBitsPerSample != saved.AudioInputBitsPerSample
            || !string.Equals(currentProfileId, saved.ControllerProfileId, StringComparison.OrdinalIgnoreCase)
            || SelectedControllerSlotIndex != saved.ControllerSlotIndex
            || ControllerDeadzonePercent != saved.ControllerDeadzonePercent
            || !string.Equals(currentTargetId, saved.ControllerTargetProfileId, StringComparison.OrdinalIgnoreCase)
            || mappingsDirty
            || portAssignmentsDirty;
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

    private void OnPortAssignmentChanged(ControllerPortAssignmentRow row)
    {
        if (_isSyncing)
        {
            return;
        }

        _hasExplicitGlobalPortAssignments = true;
        ClearStatusFeedback();
        UpdateDraftState();
    }

    private List<ControllerSlotOption> BuildPortSlotOptions()
    {
        List<ControllerSlotOption> options = [new(-1, FormatPortSlotLabel(-1))];
        for (int slot = 0; slot < IGamepadInputService.MaxSlots; slot++)
        {
            options.Add(new ControllerSlotOption(slot, FormatPortSlotLabel(slot)));
        }

        return options;
    }

    private string FormatPortSlotLabel(int slotIndex) => slotIndex < 0
        ? _localizationService.GetString("Settings_ControllerPortUnassigned")
        : _localizationService.Format("Settings_ControllerPortSlotFormat", slotIndex + 1);

    private bool PortAssignmentsMatchSaved(UserSettings saved)
    {
        List<GamepadPortAssignment>? savedGlobal = saved.ControllerPortAssignments?.GetValueOrDefault(GamepadBindingEvaluator.GlobalAssignmentKey);
        foreach (ControllerPortAssignmentRow row in PortAssignments)
        {
            int? savedExplicit = savedGlobal?.FirstOrDefault(a => a.Port == row.Port)?.SlotIndex;
            int expectedRaw = savedExplicit ?? (row.Port == 1 ? saved.ControllerSlotIndex : -1);
            int expectedSlot = expectedRaw < 0 ? -1 : Math.Clamp(expectedRaw, 0, IGamepadInputService.MaxSlots - 1);
            if (row.SelectedSlotIndex != expectedSlot)
            {
                return false;
            }
        }

        return true;
    }

    private Dictionary<string, List<GamepadPortAssignment>> BuildPersistedPortAssignments(
        Dictionary<string, List<GamepadPortAssignment>>? existingAssignments,
        bool writeGlobalPortAssignments,
        int[] selectedPortSlots)
    {
        Dictionary<string, List<GamepadPortAssignment>> result = existingAssignments is null
            ? new(StringComparer.OrdinalIgnoreCase)
            : new(existingAssignments, StringComparer.OrdinalIgnoreCase);

        List<GamepadPortAssignment>? existingGlobal = result.GetValueOrDefault(GamepadBindingEvaluator.GlobalAssignmentKey);
        if (writeGlobalPortAssignments || existingGlobal is not null)
        {
            List<GamepadPortAssignment> nextGlobal = [];
            for (int i = 0; i < PortAssignments.Count && i < selectedPortSlots.Length; i++)
            {
                int port = PortAssignments[i].Port;
                int slotIndex = selectedPortSlots[i];
                GamepadPortAssignment? existing = existingGlobal?.FirstOrDefault(a => a.Port == port);
                nextGlobal.Add(existing is not null
                    ? existing with { SlotIndex = slotIndex }
                    : new GamepadPortAssignment(port, slotIndex));
            }

            result[GamepadBindingEvaluator.GlobalAssignmentKey] = nextGlobal;
        }

        return result;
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
        StopAudioInputTest();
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

    private sealed class MonitorPcmRing
    {
        private readonly short[] _buffer = new short[16_384];
        private readonly Lock _lock = new();
        private int _head;
        private int _tail;
        private int _count;

        public void Write(ReadOnlySpan<short> samples)
        {
            lock (_lock)
            {
                foreach (short sample in samples)
                {
                    if (_count == _buffer.Length)
                    {
                        _head = (_head + 1) % _buffer.Length;
                        _count--;
                    }

                    _buffer[_tail] = sample;
                    _tail = (_tail + 1) % _buffer.Length;
                    _count++;
                }
            }
        }

        public int Read(Span<short> destination)
        {
            lock (_lock)
            {
                int toRead = Math.Min(destination.Length, _count);
                for (int i = 0; i < toRead; i++)
                {
                    destination[i] = _buffer[_head];
                    _head = (_head + 1) % _buffer.Length;
                }

                _count -= toRead;
                if (toRead < destination.Length)
                {
                    destination[toRead..].Clear();
                }

                return toRead;
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _head = 0;
                _tail = 0;
                _count = 0;
            }
        }
    }
}
