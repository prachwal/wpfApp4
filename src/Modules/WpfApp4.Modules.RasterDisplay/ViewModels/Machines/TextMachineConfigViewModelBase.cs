using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Modules.RasterDisplay.Terminal;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Machines;

/// <summary>
/// Base MVVM configuration ViewModel for a text-mode retro machine.
/// Subclasses define machine-specific hardware options (e.g., Amstrad CPC Mode 0/1/2,
/// DEC VT100 80/132 columns, IBM PC adapter selection) and raise <see cref="ConfigurationChanged"/>
/// whenever any parameter changes so the host reloads the raster surface immediately.
/// </summary>
public abstract partial class TextMachineConfigViewModelBase : ObservableObject
{
    private bool _suppressNotifications;

    protected TextMachineConfigViewModelBase(
        ILocalizationService localizationService,
        IReadOnlyList<RasterGlyphFont> availableFonts)
    {
        ArgumentNullException.ThrowIfNull(localizationService);
        ArgumentNullException.ThrowIfNull(availableFonts);

        Loc = localizationService;
        AvailableFonts = availableFonts;
        AvailableScenes = Enum.GetValues<TerminalDemoScene>();
        AvailableColorSchemes = TerminalColorSchemes.All;
        AvailableMonitorModes = Enum.GetValues<RasterMonitorMode>();
    }

    public ILocalizationService Loc { get; }

    public abstract string MachineId { get; }

    public abstract string DisplayName { get; }

    public abstract string HardwareSummary { get; }

    public IReadOnlyList<RasterGlyphFont> AvailableFonts { get; }

    public IReadOnlyList<TerminalDemoScene> AvailableScenes { get; }

    public IReadOnlyList<TerminalColorScheme> AvailableColorSchemes { get; }

    public IReadOnlyList<RasterMonitorMode> AvailableMonitorModes { get; }

    [ObservableProperty]
    public partial RasterGlyphFont? SelectedFont { get; set; }

    [ObservableProperty]
    public partial TerminalDemoScene SelectedScene { get; set; } = TerminalDemoScene.SystemBootBanner;

    [ObservableProperty]
    public partial TerminalColorScheme SelectedColorScheme { get; set; } = TerminalColorSchemes.VgaDos;

    [ObservableProperty]
    public partial RasterMonitorMode SelectedMonitorMode { get; set; } = RasterMonitorMode.Color;

    [ObservableProperty]
    public partial int Columns { get; set; } = 80;

    [ObservableProperty]
    public partial int Rows { get; set; } = 25;

    [ObservableProperty]
    public partial double TargetAspectX { get; set; } = 4.0;

    [ObservableProperty]
    public partial double TargetAspectY { get; set; } = 3.0;

    [ObservableProperty]
    public partial int BorderHorizontalPixels { get; set; }

    [ObservableProperty]
    public partial int BorderVerticalPixels { get; set; }

    [ObservableProperty]
    public partial string CustomText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string GridBadgeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FontSummaryText { get; set; } = string.Empty;

    public event EventHandler? ConfigurationChanged;

    public virtual TextScreenConfig BuildTextScreenConfig() => new()
    {
        Columns = Math.Clamp(Columns, TextScreenConfig.MinColumns, TextScreenConfig.MaxColumns),
        Rows = Math.Clamp(Rows, TextScreenConfig.MinRows, TextScreenConfig.MaxRows),
        TargetDisplayAspectX = TargetAspectX,
        TargetDisplayAspectY = TargetAspectY,
        BorderHorizontalPixels = Math.Max(0, BorderHorizontalPixels),
        BorderVerticalPixels = Math.Max(0, BorderVerticalPixels)
    };

    public virtual RasterDisplayConfig BuildRasterConfig(
        RasterScalingMode scalingMode,
        RasterFilterMode filterMode,
        RasterRotation rotation)
    {
        TextScreenConfig textScreen = BuildTextScreenConfig();
        RasterDisplayConfig baseConfig = new()
        {
            ScalingMode = scalingMode,
            FilterMode = filterMode,
            Rotation = rotation,
            MonitorMode = SelectedMonitorMode,
            PixelFormat = RasterPixelFormat.Bgra32
        };

        if (SelectedFont is { } font)
        {
            return textScreen.ToRasterConfig(font, baseConfig);
        }

        return baseConfig with { TextScreen = textScreen };
    }

    [RelayCommand]
    public void ResetDefaults()
    {
        RunBatchUpdate(ApplyMachineDefaults);
    }

    protected abstract void ApplyMachineDefaults();

    protected void InitializeDefaults()
    {
        _suppressNotifications = true;
        try
        {
            ApplyMachineDefaults();
            UpdateSummaries();
        }
        finally
        {
            _suppressNotifications = false;
        }
    }

    protected void RunBatchUpdate(Action update)
    {
        _suppressNotifications = true;
        try
        {
            update();
            UpdateSummaries();
        }
        finally
        {
            _suppressNotifications = false;
        }

        RaiseConfigurationChanged();
    }

    protected RasterGlyphFont? FindFont(params string[] preferredIds)
    {
        foreach (string id in preferredIds)
        {
            RasterGlyphFont? match = AvailableFonts.FirstOrDefault(
                f => string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return AvailableFonts.Count > 0 ? AvailableFonts[0] : null;
    }

    protected void NotifyMachinePropertyChanged()
    {
        if (_suppressNotifications)
        {
            return;
        }

        UpdateSummaries();
        RaiseConfigurationChanged();
    }

    protected void UpdateSummaries()
    {
        GridBadgeText = string.Create(CultureInfo.InvariantCulture, $"{Columns}×{Rows}");
        if (SelectedFont is { } font)
        {
            int pxW = Columns * font.GlyphWidth + BorderHorizontalPixels * 2;
            int pxH = Rows * font.GlyphHeight + BorderVerticalPixels * 2;
            FontSummaryText = string.Create(
                CultureInfo.InvariantCulture,
                $"{font.FileName}  •  {font.GlyphWidth}×{font.GlyphHeight} px  •  {pxW}×{pxH} px");
        }
        else
        {
            FontSummaryText = string.Empty;
        }
    }

    private void RaiseConfigurationChanged()
    {
        ConfigurationChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedFontChanged(RasterGlyphFont? value) => NotifyMachinePropertyChanged();

    partial void OnSelectedSceneChanged(TerminalDemoScene value) => NotifyMachinePropertyChanged();

    partial void OnSelectedColorSchemeChanged(TerminalColorScheme value) => NotifyMachinePropertyChanged();

    partial void OnSelectedMonitorModeChanged(RasterMonitorMode value) => NotifyMachinePropertyChanged();

    partial void OnColumnsChanged(int value) => NotifyMachinePropertyChanged();

    partial void OnRowsChanged(int value) => NotifyMachinePropertyChanged();

    partial void OnBorderHorizontalPixelsChanged(int value) => NotifyMachinePropertyChanged();

    partial void OnBorderVerticalPixelsChanged(int value) => NotifyMachinePropertyChanged();

    partial void OnCustomTextChanged(string value)
    {
        if (!_suppressNotifications && SelectedScene == TerminalDemoScene.CustomTerminalText)
        {
            RaiseConfigurationChanged();
        }
    }
}
