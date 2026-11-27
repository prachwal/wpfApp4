using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Modules.RasterDisplay.Terminal;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Machines;

public sealed partial class AmstradCpcMachineViewModel : TextMachineConfigViewModelBase
{
    public AmstradCpcMachineViewModel(
        ILocalizationService localizationService,
        IReadOnlyList<RasterGlyphFont> availableFonts)
        : base(localizationService, availableFonts)
    {
        InitializeDefaults();
    }

    public override string MachineId => "amstrad-cpc";

    public override string DisplayName => "Amstrad CPC 464 / 6128";

    public override string HardwareSummary => "Z80A 4 MHz • Gate Array • Mode 0/1/2 • 4:3 CRT";

    [ObservableProperty]
    public partial int VideoMode { get; set; } = 1;

    [ObservableProperty]
    public partial bool ShowCrtBorder { get; set; }

    [ObservableProperty]
    public partial bool UseGreenMonitorGt65 { get; set; }

    [RelayCommand]
    private void SetVideoMode(string? modeText)
    {
        if (!int.TryParse(modeText, CultureInfo.InvariantCulture, out int mode) || mode is < 0 or > 2)
        {
            return;
        }

        RunBatchUpdate(() =>
        {
            VideoMode = mode;
            Columns = mode switch { 0 => 20, 2 => 80, _ => 40 };
            Rows = 25;
        });
    }

    partial void OnShowCrtBorderChanged(bool value)
    {
        RunBatchUpdate(() =>
        {
            BorderHorizontalPixels = value ? 8 : 0;
            BorderVerticalPixels = value ? 8 : 0;
        });
    }

    partial void OnUseGreenMonitorGt65Changed(bool value)
    {
        RunBatchUpdate(() =>
        {
            SelectedMonitorMode = value ? RasterMonitorMode.MonochromeGreen : RasterMonitorMode.Color;
        });
    }

    protected override void ApplyMachineDefaults()
    {
        VideoMode = 1;
        ShowCrtBorder = false;
        UseGreenMonitorGt65 = false;
        Columns = 40;
        Rows = 25;
        TargetAspectX = 4.0;
        TargetAspectY = 3.0;
        BorderHorizontalPixels = 0;
        BorderVerticalPixels = 0;
        SelectedFont = FindFont("amstrad-cpc-8x8", "ibm-bios-8x8");
        SelectedColorScheme = TerminalColorSchemes.AmstradCpcBlue;
        SelectedMonitorMode = RasterMonitorMode.Color;
        SelectedScene = TerminalDemoScene.SystemBootBanner;
        CustomText = "Amstrad 64K Microcomputer (v1)\n(c)1984 Amstrad Consumer Electronics\n\nBASIC 1.0\n\nReady\nMODE 1\n";
    }
}
