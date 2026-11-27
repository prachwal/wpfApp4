using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.Modules.RasterDisplay.Services;
using WpfApp4.RasterDisplay;
using WpfApp4.Services;

namespace WpfApp4.ViewModels;

public sealed partial class RasterDisplayViewModel : ViewModelBase, IDisposable
{
    private readonly ILocalizationService _localizationService;
    private readonly IRasterPopOutWindowService _popOutWindowService;
    private readonly RasterTestPatternGenerator _generator;
    private readonly DispatcherTimer? _metricsTimer;
    private bool _suppressPresetSync;
    private bool _disposed;

    public RasterDisplayViewModel(
        IRasterDisplaySurface surface,
        ILocalizationService localizationService,
        IRasterPopOutWindowService popOutWindowService)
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
        Rotations = Enum.GetValues<RasterRotation>();
        TestPatterns = Enum.GetValues<RasterTestPattern>();

        _suppressPresetSync = true;
        try
        {
            SyncFieldsFromConfig(surface.Config);
            SelectedPreset = Presets[0];
        }
        finally
        {
            _suppressPresetSync = false;
        }

        UpdateDerivedGeometryText(surface.Config);
        RefreshMetrics();

        if (Dispatcher.FromThread(Thread.CurrentThread) is not null)
        {
            _metricsTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _metricsTimer.Tick += OnMetricsTimerTick;
        }
    }

    public ILocalizationService Loc => _localizationService;

    public override string Title => _localizationService.GetString("RasterDisplay_Title");

    public IRasterDisplaySurface Surface { get; }

    public IReadOnlyList<RasterDisplayPreset> Presets { get; }

    public IReadOnlyList<RasterScalingMode> ScalingModes { get; }

    public IReadOnlyList<RasterFilterMode> FilterModes { get; }

    public IReadOnlyList<RasterRotation> Rotations { get; }

    public IReadOnlyList<RasterTestPattern> TestPatterns { get; }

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
    public partial RasterRotation SelectedRotation { get; set; }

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
            ApplyConfig();
        }
    }

    partial void OnSelectedFilterModeChanged(RasterFilterMode value)
    {
        if (!_suppressPresetSync)
        {
            ApplyConfig();
        }
    }

    partial void OnSelectedRotationChanged(RasterRotation value)
    {
        if (!_suppressPresetSync)
        {
            ApplyConfig();
        }
    }

    partial void OnSelectedTestPatternChanged(RasterTestPattern value)
    {
        _generator.Pattern = value;
        if (!IsRunning)
        {
            _generator.RenderSingleFrame();
        }
    }

    partial void OnIsBenchmarkModeChanged(bool value)
    {
        _generator.BenchmarkMode = value;
        Surface.ResetMetrics();
        if (value && !IsRunning)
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
            CropLeft = CropLeft,
            CropTop = CropTop,
            CropRight = CropRight,
            CropBottom = CropBottom
        };

        try
        {
            candidate.Validate();
            ValidationMessage = string.Empty;
            Surface.Configure(candidate);
            UpdateDerivedGeometryText(candidate);

            if (!IsRunning)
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
            StopGenerator();
        }
        else
        {
            StartGenerator();
        }
    }

    [RelayCommand]
    private void StepFrame()
    {
        if (IsRunning)
        {
            StopGenerator();
        }

        _generator.RenderSingleFrame();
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
                _generator.RenderSingleFrame();
            }
        }
    }

    public override void OnNavigatedTo()
    {
        if (Surface.FrameVersion == 0)
        {
            _generator.RenderSingleFrame();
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
        _localizationService.LanguageChanged -= OnLanguageChanged;
        _popOutWindowService.WindowClosed -= OnPopOutWindowClosed;
        _popOutWindowService.Close();
        _generator.Dispose();
    }

    private void StartGenerator()
    {
        _generator.Pattern = SelectedTestPattern;
        _generator.BenchmarkMode = IsBenchmarkMode;
        _generator.Start();
        IsRunning = true;
        _metricsTimer?.Start();
    }

    private void StopGenerator()
    {
        _generator.Stop();
        IsRunning = false;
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
        CropLeft = config.CropLeft;
        CropTop = config.CropTop;
        CropRight = config.CropRight;
        CropBottom = config.CropBottom;
    }

    private void UpdateDerivedGeometryText(RasterDisplayConfig config)
    {
        GeometrySummaryText = string.Create(
            CultureInfo.InvariantCulture,
            $"{config.OutputWidth}×{config.OutputHeight}  •  PAR {config.PixelAspectX:0.##}:{config.PixelAspectY:0.##}  •  DAR {config.DisplayAspectRatio:F3}:1");
    }

    private void OnMetricsTimerTick(object? sender, EventArgs e)
    {
        RefreshMetrics();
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
