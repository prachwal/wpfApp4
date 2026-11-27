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

namespace WpfApp4.ViewModels;

public sealed partial class RasterDisplayViewModel : ViewModelBase, IDisposable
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
        Rotations = Enum.GetValues<RasterRotation>();
        MonitorModes = Enum.GetValues<RasterMonitorMode>();
        TestPatterns = Enum.GetValues<RasterTestPattern>();
        TerminalScenes = Enum.GetValues<TerminalDemoScene>();
        ColorSchemes = TerminalColorSchemes.All;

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

        _suppressPresetSync = true;
        try
        {
            SyncFieldsFromConfig(surface.Config);
            SelectedPreset = Presets[0];
            ApplyDefaultFontAndPaletteForPreset(Presets[0].Id);
        }
        finally
        {
            _suppressPresetSync = false;
        }

        UpdateDerivedGeometryText(surface.Config);
        UpdateTerminalGridSummary();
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

    public IReadOnlyList<RasterRotation> Rotations { get; }

    public IReadOnlyList<RasterMonitorMode> MonitorModes { get; }

    public IReadOnlyList<RasterTestPattern> TestPatterns { get; }

    public IReadOnlyList<RasterGlyphFont> GlyphFonts { get; }

    public IReadOnlyList<TerminalDemoScene> TerminalScenes { get; }

    public IReadOnlyList<TerminalColorScheme> ColorSchemes { get; }

    [ObservableProperty]
    public partial int ActiveDemoTabIndex { get; set; }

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
    public partial RasterGlyphFont? SelectedGlyphFont { get; set; }

    [ObservableProperty]
    public partial TerminalDemoScene SelectedTerminalScene { get; set; } = TerminalDemoScene.SystemBootBanner;

    [ObservableProperty]
    public partial TerminalColorScheme? SelectedColorScheme { get; set; }

    [ObservableProperty]
    public partial string TerminalCustomText { get; set; } =
        "WPFAPP4 RETRO TERMINAL\n" +
        "----------------------\n" +
        "10 PRINT \"HELLO RASTER!\"\n" +
        "20 GOTO 10\n\n" +
        "READY.\n";

    [ObservableProperty]
    public partial string TerminalGridSummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial int TerminalColumns { get; set; } = 80;

    [ObservableProperty]
    public partial int TerminalRows { get; set; } = 25;

    [ObservableProperty]
    public partial int AmstradCpcMode { get; set; } = 1;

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

    partial void OnActiveDemoTabIndexChanged(int value)
    {
        if (value == GlyphTerminalTabIndex)
        {
            _generator.Stop();
            ApplyTerminalTextScreenConfig();
            RenderCurrentDemoFrame();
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
            ApplyDefaultFontAndPaletteForPreset(value.Id);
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

    partial void OnSelectedGlyphFontChanged(RasterGlyphFont? value)
    {
        if (_suppressPresetSync)
        {
            return;
        }

        if (ActiveDemoTabIndex == GlyphTerminalTabIndex)
        {
            ApplyTerminalTextScreenConfig();
            RenderTerminalFrame();
        }
        else
        {
            UpdateTerminalGridSummary();
        }
    }

    partial void OnSelectedTerminalSceneChanged(TerminalDemoScene value)
    {
        if (!_suppressPresetSync && ActiveDemoTabIndex == GlyphTerminalTabIndex)
        {
            RenderTerminalFrame();
        }
    }

    partial void OnSelectedColorSchemeChanged(TerminalColorScheme? value)
    {
        if (!_suppressPresetSync && ActiveDemoTabIndex == GlyphTerminalTabIndex)
        {
            RenderTerminalFrame();
        }
    }

    partial void OnTerminalCustomTextChanged(string value)
    {
        if (!_suppressPresetSync && ActiveDemoTabIndex == GlyphTerminalTabIndex && SelectedTerminalScene == TerminalDemoScene.CustomTerminalText)
        {
            RenderTerminalFrame();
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
            PixelFormat = ActiveDemoTabIndex == GlyphTerminalTabIndex
                ? RasterPixelFormat.Bgra32
                : SelectedTestPattern switch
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
            CropBottom = CropBottom
        };

        try
        {
            candidate.Validate();
            ValidationMessage = string.Empty;

            if (ActiveDemoTabIndex == GlyphTerminalTabIndex && SelectedGlyphFont is { } font)
            {
                TextScreenConfig textScreen = BuildCurrentTextScreenConfig();
                candidate = textScreen.ToRasterConfig(font, candidate);
                SyncPixelFieldsOnly(candidate);
            }

            Surface.Configure(candidate);
            UpdateDerivedGeometryText(candidate);
            UpdateTerminalGridSummary();

            if (!IsRunning || ActiveDemoTabIndex == GlyphTerminalTabIndex)
            {
                RenderCurrentDemoFrame();
            }
        }
        catch (ArgumentOutOfRangeException ex)
        {
            ValidationMessage = ex.Message;
        }
    }

    [RelayCommand]
    private void ApplyTerminalGrid()
    {
        ApplyTerminalTextScreenConfig();
        if (ActiveDemoTabIndex == GlyphTerminalTabIndex)
        {
            RenderTerminalFrame();
        }
    }

    [RelayCommand]
    private void SetTerminalGridPreset(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec))
        {
            return;
        }

        string[] parts = spec.Split('x', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 2
            && int.TryParse(parts[0], CultureInfo.InvariantCulture, out int cols)
            && int.TryParse(parts[1], CultureInfo.InvariantCulture, out int rows))
        {
            TerminalColumns = cols;
            TerminalRows = rows;
            ApplyTerminalGrid();
        }
    }

    [RelayCommand]
    private void SetAmstradMode(string? modeText)
    {
        if (!int.TryParse(modeText, CultureInfo.InvariantCulture, out int mode) || mode is < 0 or > 2)
        {
            return;
        }

        AmstradCpcMode = mode;
        RasterDisplayConfig cpcConfig = RasterDisplayPresets.CreateAmstradCpcConfig(mode) with
        {
            ScalingMode = SelectedScalingMode,
            FilterMode = SelectedFilterMode,
            Rotation = SelectedRotation,
            MonitorMode = SelectedMonitorMode
        };

        _suppressPresetSync = true;
        try
        {
            SelectedPreset = RasterDisplayPresets.AmstradCpc;
            SyncFieldsFromConfig(cpcConfig);
            ApplyDefaultFontAndPaletteForPreset(RasterDisplayPresets.AmstradCpc.Id);
        }
        finally
        {
            _suppressPresetSync = false;
        }

        Surface.Configure(cpcConfig);
        UpdateDerivedGeometryText(cpcConfig);
        UpdateTerminalGridSummary();
        RenderCurrentDemoFrame();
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
        _popOutWindowService.Close();
        _generator.Dispose();
    }

    private void StartPlayback()
    {
        IsRunning = true;
        _metricsTimer?.Start();

        if (ActiveDemoTabIndex == GlyphTerminalTabIndex)
        {
            RenderTerminalFrame();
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
            RenderTerminalFrame();
        }
        else
        {
            _generator.RenderSingleFrame();
        }
    }

    private void RenderTerminalFrame()
    {
        if (SelectedGlyphFont is not { } font)
        {
            return;
        }

        TextScreenConfig textScreen = BuildCurrentTextScreenConfig();
        int tick = Interlocked.Increment(ref _terminalTick);
        RasterTerminalRenderer.RenderScene(
            Surface,
            font,
            SelectedTerminalScene,
            SelectedColorScheme ?? TerminalColorSchemes.C64Blue,
            TerminalCustomText,
            tick,
            textScreen);

        UpdateDerivedGeometryText(Surface.Config);
        UpdateTerminalGridSummary();
    }

    private TextScreenConfig BuildCurrentTextScreenConfig()
    {
        TextScreenConfig? presetText = SelectedPreset?.Config.TextScreen;
        return new TextScreenConfig
        {
            Columns = Math.Clamp(TerminalColumns, TextScreenConfig.MinColumns, TextScreenConfig.MaxColumns),
            Rows = Math.Clamp(TerminalRows, TextScreenConfig.MinRows, TextScreenConfig.MaxRows),
            TargetDisplayAspectX = presetText?.TargetDisplayAspectX ?? 4.0,
            TargetDisplayAspectY = presetText?.TargetDisplayAspectY ?? 3.0,
            BorderHorizontalPixels = presetText?.BorderHorizontalPixels ?? 0,
            BorderVerticalPixels = presetText?.BorderVerticalPixels ?? 0
        };
    }

    private void ApplyTerminalTextScreenConfig()
    {
        if (SelectedGlyphFont is not { } font)
        {
            return;
        }

        try
        {
            TextScreenConfig textScreen = BuildCurrentTextScreenConfig();
            textScreen.Validate();
            RasterDisplayConfig next = textScreen.ToRasterConfig(font, Surface.Config with
            {
                ScalingMode = SelectedScalingMode,
                FilterMode = SelectedFilterMode,
                Rotation = SelectedRotation,
                MonitorMode = SelectedMonitorMode
            });

            ValidationMessage = string.Empty;
            SyncPixelFieldsOnly(next);
            Surface.Configure(next);
            UpdateDerivedGeometryText(next);
            UpdateTerminalGridSummary();
        }
        catch (ArgumentOutOfRangeException ex)
        {
            ValidationMessage = ex.Message;
        }
    }

    private void SyncPixelFieldsOnly(RasterDisplayConfig config)
    {
        ResolutionWidth = config.Width;
        ResolutionHeight = config.Height;
        PixelAspectX = config.PixelAspectX;
        PixelAspectY = config.PixelAspectY;
    }

    private void ApplyDefaultFontAndPaletteForPreset(string presetId)
    {
        (string fontId, TerminalColorScheme scheme) = presetId switch
        {
            "vga-13h" => ("ibm-bios-8x8", TerminalColorSchemes.VgaDos),
            "cga-hires" => ("ibm-cga-8x8", TerminalColorSchemes.VgaDos),
            "vga-text" => ("ibm-vga-8x16", TerminalColorSchemes.VgaDos),
            "amiga-pal" => ("linux-psf-8x16", TerminalColorSchemes.GreenPhosphor),
            "c64-pal" => ("c64-petscii-8x8", TerminalColorSchemes.C64Blue),
            "zx-spectrum" => ("zx-spectrum-8x8", TerminalColorSchemes.ZxSpectrum),
            "amstrad-cpc" => ("amstrad-cpc-8x8", TerminalColorSchemes.AmstradCpcBlue),
            "nes-ntsc" => ("zx-spectrum-8x8", TerminalColorSchemes.ZxSpectrum),
            "gameboy" => ("zx-spectrum-8x8", TerminalColorSchemes.GreenPhosphor),
            "arcade-tate" => ("ibm-bios-8x8", TerminalColorSchemes.AmberCrt),
            "dec-vt100" => ("dec-vt100-10x10", TerminalColorSchemes.VgaDos),
            "ibm-mda" => ("ibm-mda-8x14", TerminalColorSchemes.VgaDos),
            "apple-1" => ("apple1-2513-7x8", TerminalColorSchemes.VgaDos),
            "kaypro-10" => ("kaypro10-8x16", TerminalColorSchemes.VgaDos),
            _ => ("ibm-vga-8x16", TerminalColorSchemes.VgaDos)
        };

        SelectedGlyphFont = GlyphFonts.FirstOrDefault(f => string.Equals(f.Id, fontId, StringComparison.Ordinal))
            ?? (GlyphFonts.Count > 0 ? GlyphFonts[0] : null);
        SelectedColorScheme = scheme;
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
        if (config.TextScreen is { } textScreen)
        {
            TerminalColumns = textScreen.Columns;
            TerminalRows = textScreen.Rows;
        }

        CropLeft = config.CropLeft;
        CropTop = config.CropTop;
        CropRight = config.CropRight;
        CropBottom = config.CropBottom;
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

    private void UpdateTerminalGridSummary()
    {
        if (SelectedGlyphFont is not { } font)
        {
            TerminalGridSummaryText = string.Empty;
            return;
        }

        (int cols, int rows) = RasterTerminalRenderer.ComputeGridSize(Surface.Config, font);
        TerminalGridSummaryText = string.Create(
            CultureInfo.InvariantCulture,
            $"{cols}×{rows}  •  {font.GlyphWidth}×{font.GlyphHeight} px  •  {font.FileName}");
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
                // Skip unavailable binary font assets gracefully in isolated/headless environments.
            }
        }

        return loaded;
    }

    private void OnMetricsTimerTick(object? sender, EventArgs e)
    {
        RefreshMetrics();
    }

    private void OnTerminalAnimTick(object? sender, EventArgs e)
    {
        if (ActiveDemoTabIndex == GlyphTerminalTabIndex && IsRunning)
        {
            RenderTerminalFrame();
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
