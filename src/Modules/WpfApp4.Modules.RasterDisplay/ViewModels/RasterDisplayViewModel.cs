using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Modules.RasterDisplay.Glyphs;
using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.Modules.RasterDisplay.Services;
using WpfApp4.Modules.RasterDisplay.Terminal;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;
using WpfApp4.ViewModels.Machines;

namespace WpfApp4.ViewModels;

public sealed partial class RasterDisplayViewModel : ViewModelBase, IRasterDisplayController, IDisposable
{
    private const int TestPatternsTabIndex = 0;
    private const int GlyphTerminalTabIndex = 1;

    private readonly ILocalizationService _localizationService;
    private readonly IRasterPopOutWindowService _popOutWindowService;
    private readonly RasterTestPatternGenerator _generator;
    private readonly DispatcherTimer? _metricsTimer;
    private readonly DispatcherTimer? _terminalAnimTimer;
    private bool _suppressPresetSync;
    private bool _disposed;
    private int _terminalTick;

    public RasterDisplayViewModel(
        IRasterDisplaySurface surface,
        ILocalizationService localizationService,
        IRasterPopOutWindowService popOutWindowService,
        IEnumerable<IGlyphFontSource>? glyphFontSources = null)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(popOutWindowService);

        Surface = surface;
        _localizationService = localizationService;
        _popOutWindowService = popOutWindowService;
        _generator = new RasterTestPatternGenerator(surface);

        _localizationService.LanguageChanged += OnLanguageChanged;
        _popOutWindowService.WindowClosed += OnPopOutWindowClosed;

        Presets = RasterDisplayPresets.All;
        ScalingModes = Enum.GetValues<RasterScalingMode>();
        FilterModes = Enum.GetValues<RasterFilterMode>();
        RendererModes = Enum.GetValues<RasterRendererMode>();
        Rotations = Enum.GetValues<RasterRotation>();
        MonitorModes = Enum.GetValues<RasterMonitorMode>();
        TestPatterns = Enum.GetValues<RasterTestPattern>();
        RefreshModes = Enum.GetValues<RasterRefreshMode>();

        IEnumerable<IGlyphFontSource> sources = glyphFontSources ??
        [
            new IbmVga16FontSource(),
            new IbmBios8FontSource(),
            new LinuxPsfFontSource(),
            new Commodore64LowerFontSource(),
            new ZxSpectrumCh8FontSource(),
            new DecVt100RomFontSource(),
            new Apple1RomFontSource(),
            new IbmCga8RomFontSource(),
            new IbmMda14RomFontSource(),
            new Kaypro10RomFontSource(),
            new AmstradCpcRomFontSource()
        ];

        GlyphFonts = LoadFonts(sources);

        TextMachines =
        [
            new AmstradCpcMachineViewModel(_localizationService, GlyphFonts),
            new Commodore64MachineViewModel(_localizationService, GlyphFonts),
            new ZxSpectrumMachineViewModel(_localizationService, GlyphFonts),
            new IbmPcTextMachineViewModel(_localizationService, GlyphFonts),
            new DecVt100MachineViewModel(_localizationService, GlyphFonts),
            new Kaypro10MachineViewModel(_localizationService, GlyphFonts),
            new Apple1MachineViewModel(_localizationService, GlyphFonts)
        ];

        _suppressPresetSync = true;
        try
        {
            SyncFieldsFromConfig(surface.Config);
            SelectedPreset = Presets[0];
            SelectedTextMachine = TextMachines[0];
        }
        finally
        {
            _suppressPresetSync = false;
        }

        UpdateDerivedGeometryText(surface.Config);
        UpdateRendererStatus();
        RefreshMetrics();

        if (Dispatcher.FromThread(Thread.CurrentThread) is not null)
        {
            _metricsTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _metricsTimer.Tick += OnMetricsTimerTick;

            _terminalAnimTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _terminalAnimTimer.Tick += OnTerminalAnimTick;
        }
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("RasterDisplay_Title");

    public IRasterDisplaySurface Surface { get; }

    public IReadOnlyList<RasterDisplayPreset> Presets { get; }

    public IReadOnlyList<RasterScalingMode> ScalingModes { get; }

    public IReadOnlyList<RasterFilterMode> FilterModes { get; }

    public IReadOnlyList<RasterRendererMode> RendererModes { get; }

    public IReadOnlyList<RasterRotation> Rotations { get; }

    public IReadOnlyList<RasterMonitorMode> MonitorModes { get; }

    public IReadOnlyList<RasterTestPattern> TestPatterns { get; }

    public IReadOnlyList<RasterRefreshMode> RefreshModes { get; }

    public IReadOnlyList<RasterGlyphFont> GlyphFonts { get; }

    /// <summary>
    /// Dedicated MVVM configuration ViewModels for each supported retro text-mode machine.
    /// </summary>
    public IReadOnlyList<TextMachineConfigViewModelBase> TextMachines { get; }

    [ObservableProperty]
    public partial int ActiveDemoTabIndex { get; set; }

    [ObservableProperty]
    public partial TextMachineConfigViewModelBase? SelectedTextMachine { get; set; }

    [ObservableProperty]
    public partial RasterDisplayPreset? SelectedPreset { get; set; }

    [ObservableProperty]
    public partial int ResolutionWidth { get; set; }

    [ObservableProperty]
    public partial int ResolutionHeight { get; set; }

    [ObservableProperty]
    public partial double PixelAspectX { get; set; }

    [ObservableProperty]
    public partial double PixelAspectY { get; set; }

    [ObservableProperty]
    public partial RasterScalingMode SelectedScalingMode { get; set; }

    [ObservableProperty]
    public partial RasterFilterMode SelectedFilterMode { get; set; }

    [ObservableProperty]
    public partial RasterRendererMode SelectedRenderer { get; set; }

    [ObservableProperty]
    public partial string RendererStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial RasterRotation SelectedRotation { get; set; }

    [ObservableProperty]
    public partial RasterMonitorMode SelectedMonitorMode { get; set; }

    [ObservableProperty]
    public partial int CropLeft { get; set; }

    [ObservableProperty]
    public partial int CropTop { get; set; }

    [ObservableProperty]
    public partial int CropRight { get; set; }

    [ObservableProperty]
    public partial int CropBottom { get; set; }

    [ObservableProperty]
    public partial RasterTestPattern SelectedTestPattern { get; set; } = RasterTestPattern.AspectCalibrationGrid;

    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    public partial bool IsBenchmarkMode { get; set; }

    [ObservableProperty]
    public partial RasterRefreshMode RefreshMode { get; set; }

    /// <summary>Frames per second when <see cref="RasterRefreshMode.Paced"/>; the generator clamps it to 1..1000.</summary>
    [ObservableProperty]
    public partial int FrameRateLimit { get; set; } = 60;

    /// <summary>Frames of delay for <see cref="RasterTestPattern.DelayedScene"/>.</summary>
    [ObservableProperty]
    public partial int DelayFrames { get; set; } = 30;

    /// <summary>CRT look strength, 0 (off) to <see cref="RasterDisplayConfig.MaxCrtStrength"/>.</summary>
    [ObservableProperty]
    public partial int CrtStrength { get; set; }

    [ObservableProperty]
    public partial bool IsPopOutOpen { get; set; }

    [ObservableProperty]
    public partial bool ShowHudOverlay { get; set; } = true;

    [ObservableProperty]
    public partial string ValidationMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PresentedFpsText { get; set; } = "0.0";

    [ObservableProperty]
    public partial string SubmittedFpsText { get; set; } = "0.0";

    [ObservableProperty]
    public partial string FrameTimeText { get; set; } = "0.00 ms";

    [ObservableProperty]
    public partial string BlitTimeText { get; set; } = "0.0 µs";

    [ObservableProperty]
    public partial string DroppedFramesText { get; set; } = "0";

    [ObservableProperty]
    public partial string GeometrySummaryText { get; set; } = string.Empty;

    partial void OnSelectedTextMachineChanged(
        TextMachineConfigViewModelBase? oldValue,
        TextMachineConfigViewModelBase? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.ConfigurationChanged -= OnTextMachineConfigurationChanged;
        }

        if (newValue is not null)
        {
            newValue.ConfigurationChanged += OnTextMachineConfigurationChanged;
        }

        if (!_suppressPresetSync && ActiveDemoTabIndex == GlyphTerminalTabIndex)
        {
            ReloadFromSelectedTextMachine();
        }
    }

    partial void OnActiveDemoTabIndexChanged(int value)
    {
        if (value == GlyphTerminalTabIndex)
        {
            _generator.Stop();
            ReloadFromSelectedTextMachine();
            if (IsRunning)
            {
                _terminalAnimTimer?.Start();
            }
        }
        else
        {
            _terminalAnimTimer?.Stop();
            if (SelectedPreset is { } preset)
            {
                _suppressPresetSync = true;
                try
                {
                    SyncFieldsFromConfig(preset.Config);
                }
                finally
                {
                    _suppressPresetSync = false;
                }

                ApplyConfig();
            }

            if (IsRunning)
            {
                StartGenerator();
            }
            else
            {
                RenderCurrentDemoFrame();
            }
        }
    }

    partial void OnSelectedPresetChanged(RasterDisplayPreset? value)
    {
        if (_suppressPresetSync || value is null)
        {
            return;
        }

        _suppressPresetSync = true;
        try
        {
            SyncFieldsFromConfig(value.Config);
            SelectedTestPattern = value.Config.PixelFormat switch
            {
                RasterPixelFormat.Indexed8 => RasterTestPattern.PaletteCycleIndexed8,
                RasterPixelFormat.Rgb565 => RasterTestPattern.Rgb565Gradient,
                _ => SelectedTestPattern
            };
        }
        finally
        {
            _suppressPresetSync = false;
        }

        ApplyConfig();
    }

    partial void OnSelectedScalingModeChanged(RasterScalingMode value)
    {
        if (!_suppressPresetSync)
        {
            ApplyActiveConfiguration();
        }
    }

    partial void OnSelectedFilterModeChanged(RasterFilterMode value)
    {
        UpdateRendererStatus();
        if (!_suppressPresetSync)
        {
            ApplyActiveConfiguration();
        }
    }

    partial void OnSelectedRendererChanged(RasterRendererMode value)
    {
        UpdateRendererStatus();
        if (!_suppressPresetSync)
        {
            ApplyActiveConfiguration();
        }
    }

    partial void OnSelectedRotationChanged(RasterRotation value)
    {
        if (!_suppressPresetSync)
        {
            ApplyActiveConfiguration();
        }
    }

    partial void OnSelectedMonitorModeChanged(RasterMonitorMode value)
    {
        if (!_suppressPresetSync)
        {
            ApplyConfig();
        }
    }

    partial void OnSelectedTestPatternChanged(RasterTestPattern value)
    {
        _generator.Pattern = value;
        if (ActiveDemoTabIndex == TestPatternsTabIndex && !IsRunning)
        {
            _generator.RenderSingleFrame();
        }
    }

    partial void OnRefreshModeChanged(RasterRefreshMode value) => _generator.RefreshMode = value;

    partial void OnFrameRateLimitChanged(int value) => _generator.FrameRateLimit = value;

    partial void OnDelayFramesChanged(int value) => _generator.DelayFrames = value;

    partial void OnCrtStrengthChanged(int value)
    {
        UpdateRendererStatus();
        if (!_suppressPresetSync)
        {
            ApplyActiveConfiguration();
        }
    }

    partial void OnIsBenchmarkModeChanged(bool value)
    {
        _generator.BenchmarkMode = value;
        Surface.ResetMetrics();
        if (value && ActiveDemoTabIndex == TestPatternsTabIndex && !IsRunning)
        {
            StartGenerator();
        }
    }

    [RelayCommand]
    private void ApplyConfig()
    {
        RasterDisplayConfig candidate = new()
        {
            Width = ResolutionWidth,
            Height = ResolutionHeight,
            PixelAspectX = PixelAspectX,
            PixelAspectY = PixelAspectY,
            PixelFormat = SelectedTestPattern switch
            {
                RasterTestPattern.PaletteCycleIndexed8 => RasterPixelFormat.Indexed8,
                RasterTestPattern.Rgb565Gradient => RasterPixelFormat.Rgb565,
                _ => RasterPixelFormat.Bgra32
            },
            ScalingMode = SelectedScalingMode,
            FilterMode = SelectedFilterMode,
            Rotation = SelectedRotation,
            MonitorMode = SelectedMonitorMode,
            CropLeft = CropLeft,
            CropTop = CropTop,
            CropRight = CropRight,
            CropBottom = CropBottom,
            CrtStrength = CrtStrength,
            Renderer = SelectedRenderer
        };

        try
        {
            candidate.Validate();
            ValidationMessage = string.Empty;
            Surface.Configure(candidate);
            UpdateDerivedGeometryText(candidate);

            if (!IsRunning && ActiveDemoTabIndex == TestPatternsTabIndex)
            {
                _generator.RenderSingleFrame();
            }
        }
        catch (ArgumentOutOfRangeException ex)
        {
            ValidationMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void TogglePlayback()
    {
        if (IsRunning)
        {
            StopPlayback();
        }
        else
        {
            StartPlayback();
        }
    }

    [RelayCommand]
    private void StepFrame()
    {
        if (IsRunning)
        {
            StopPlayback();
        }

        RenderCurrentDemoFrame();
        RefreshMetrics();
    }

    [RelayCommand]
    private void ResetMetrics()
    {
        Surface.ResetMetrics();
        RefreshMetrics();
    }

    [RelayCommand]
    private void TogglePopOutWindow()
    {
        if (_popOutWindowService.IsOpen)
        {
            _popOutWindowService.Close();
            IsPopOutOpen = false;
        }
        else
        {
            _popOutWindowService.OpenOrActivate(this);
            IsPopOutOpen = _popOutWindowService.IsOpen;
            if (Surface.FrameVersion == 0)
            {
                RenderCurrentDemoFrame();
            }
        }
    }

    public override void OnNavigatedTo()
    {
        if (Surface.FrameVersion == 0)
        {
            RenderCurrentDemoFrame();
        }

        _metricsTimer?.Start();
        RefreshMetrics();
    }

    public override void OnNavigatedFrom()
    {
        if (!_popOutWindowService.IsOpen)
        {
            _metricsTimer?.Stop();
        }
    }

    // IRasterDisplayController (MCP raster_display). Called on the UI thread by the MCP host.
    public RasterTestPattern Pattern
    {
        get => SelectedTestPattern;
        set => SelectedTestPattern = value;
    }

    public RasterFilterMode FilterMode
    {
        get => SelectedFilterMode;
        set => SelectedFilterMode = value;
    }

    public RasterRendererMode Renderer
    {
        get => SelectedRenderer;
        set => SelectedRenderer = value;
    }

    public RasterRendererMode ActiveRenderer => ResolveRenderer().Mode;

    public RasterRendererReason RendererReason => ResolveRenderer().Reason;

    private RasterRendererSelection ResolveRenderer() =>
        RasterRendererSelector.Resolve(SelectedRenderer, SelectedFilterMode, CrtStrength, RasterShaderProbe.Current);

    private void UpdateRendererStatus()
    {
        RasterRendererReason reason = ResolveRenderer().Reason;
        RendererStatusText = _localizationService.GetString($"RasterDisplay_RendererReason_{reason}");
    }

    public void Play() => StartPlayback();

    public void Halt() => StopPlayback();

    public void RefreshMetrics()
    {
        RasterDisplayMetrics m = Surface.Metrics;
        PresentedFpsText = m.PresentedFps.ToString("F1", CultureInfo.InvariantCulture);
        SubmittedFpsText = m.SubmittedFps.ToString("F1", CultureInfo.InvariantCulture);
        FrameTimeText = string.Create(CultureInfo.InvariantCulture, $"{m.FrameTimeMs:F2} ms");
        BlitTimeText = string.Create(CultureInfo.InvariantCulture, $"{m.BlitTimeUs:F1} µs");
        DroppedFramesText = m.DroppedFrames.ToString(CultureInfo.InvariantCulture);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _metricsTimer?.Stop();
        _terminalAnimTimer?.Stop();
        _localizationService.LanguageChanged -= OnLanguageChanged;
        _popOutWindowService.WindowClosed -= OnPopOutWindowClosed;
        if (SelectedTextMachine is not null)
        {
            SelectedTextMachine.ConfigurationChanged -= OnTextMachineConfigurationChanged;
        }

        _popOutWindowService.Close();
        _generator.Dispose();
    }

    private void ReloadFromSelectedTextMachine()
    {
        if (SelectedTextMachine is not { } machine || machine.SelectedFont is not { } font)
        {
            return;
        }

        try
        {
            RasterDisplayConfig next = machine.BuildRasterConfig(SelectedScalingMode, SelectedFilterMode, SelectedRotation) with
            {
                CrtStrength = CrtStrength,
                Renderer = SelectedRenderer
            };
            ValidationMessage = string.Empty;
            Surface.Configure(next);
            UpdateDerivedGeometryText(next);

            int tick = Interlocked.Increment(ref _terminalTick);
            RasterTerminalRenderer.RenderScene(
                Surface,
                font,
                machine.SelectedScene,
                machine.SelectedColorScheme,
                machine.CustomText,
                tick,
                machine.BuildTextScreenConfig());
        }
        catch (ArgumentOutOfRangeException ex)
        {
            ValidationMessage = ex.Message;
        }
    }

    private void ApplyActiveConfiguration()
    {
        if (ActiveDemoTabIndex == GlyphTerminalTabIndex)
        {
            ReloadFromSelectedTextMachine();
        }
        else
        {
            ApplyConfig();
        }
    }

    private void StartPlayback()
    {
        IsRunning = true;
        _metricsTimer?.Start();

        if (ActiveDemoTabIndex == GlyphTerminalTabIndex)
        {
            ReloadFromSelectedTextMachine();
            _terminalAnimTimer?.Start();
        }
        else
        {
            StartGenerator();
        }
    }

    private void StopPlayback()
    {
        _generator.Stop();
        _terminalAnimTimer?.Stop();
        IsRunning = false;
    }

    private void StartGenerator()
    {
        _generator.Pattern = SelectedTestPattern;
        _generator.BenchmarkMode = IsBenchmarkMode;
        _generator.Start();
        IsRunning = true;
        _metricsTimer?.Start();
    }

    private void RenderCurrentDemoFrame()
    {
        if (ActiveDemoTabIndex == GlyphTerminalTabIndex)
        {
            ReloadFromSelectedTextMachine();
        }
        else
        {
            _generator.RenderSingleFrame();
        }
    }

    private void SyncFieldsFromConfig(RasterDisplayConfig config)
    {
        ResolutionWidth = config.Width;
        ResolutionHeight = config.Height;
        PixelAspectX = config.PixelAspectX;
        PixelAspectY = config.PixelAspectY;
        SelectedScalingMode = config.ScalingMode;
        SelectedFilterMode = config.FilterMode;
        SelectedRotation = config.Rotation;
        SelectedMonitorMode = config.MonitorMode;
        CropLeft = config.CropLeft;
        CropTop = config.CropTop;
        CropRight = config.CropRight;
        CropBottom = config.CropBottom;
        CrtStrength = config.CrtStrength;
    }

    private void UpdateDerivedGeometryText(RasterDisplayConfig config)
    {
        string modeTag = config.MonitorMode switch
        {
            RasterMonitorMode.MonochromeAmber => "  •  Amber P3",
            RasterMonitorMode.MonochromeGreen => "  •  Green P31",
            RasterMonitorMode.MonochromeWhite => "  •  B&W P4",
            _ => string.Empty
        };

        GeometrySummaryText = string.Create(
            CultureInfo.InvariantCulture,
            $"{config.OutputWidth}×{config.OutputHeight}  •  PAR {config.PixelAspectX:0.##}:{config.PixelAspectY:0.##}  •  DAR {config.DisplayAspectRatio:F3}:1{modeTag}");
    }

    private static List<RasterGlyphFont> LoadFonts(IEnumerable<IGlyphFontSource> sources)
    {
        List<RasterGlyphFont> loaded = [];
        foreach (IGlyphFontSource source in sources)
        {
            try
            {
                loaded.Add(source.Load());
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                // Skip unavailable external ROM assets gracefully.
            }
        }

        return loaded;
    }

    private void OnTextMachineConfigurationChanged(object? sender, EventArgs e)
    {
        if (ActiveDemoTabIndex == GlyphTerminalTabIndex)
        {
            ReloadFromSelectedTextMachine();
        }
    }

    private void OnMetricsTimerTick(object? sender, EventArgs e)
    {
        RefreshMetrics();
    }

    private void OnTerminalAnimTick(object? sender, EventArgs e)
    {
        if (ActiveDemoTabIndex == GlyphTerminalTabIndex && IsRunning)
        {
            ReloadFromSelectedTextMachine();
        }
    }

    private void OnPopOutWindowClosed(object? sender, EventArgs e)
    {
        IsPopOutOpen = false;
    }

    private void OnLanguageChanged(object? sender, CultureInfo e)
    {
        OnPropertyChanged(nameof(Title));
    }
}
