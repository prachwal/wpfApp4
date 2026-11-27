using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Modules.RasterDisplay.Terminal;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Machines;

public sealed partial class Commodore64MachineViewModel : TextMachineConfigViewModelBase
{
    public Commodore64MachineViewModel(
        ILocalizationService localizationService,
        IReadOnlyList<RasterGlyphFont> availableFonts)
        : base(localizationService, availableFonts)
    {
        InitializeDefaults();
    }

    public override string MachineId => "c64-pal";

    public override string DisplayName => "Commodore 64 (PAL)";

    public override string HardwareSummary => "MOS 6510 • VIC-II 6569 • 40×25 PETSCII";

    [ObservableProperty]
    public partial bool ShowVicBorder { get; set; } = true;

    [RelayCommand]
    private void SetMonitorPreset(string? mode)
    {
        RunBatchUpdate(() =>
        {
            SelectedMonitorMode = mode switch
            {
                "green" => RasterMonitorMode.MonochromeGreen,
                "amber" => RasterMonitorMode.MonochromeAmber,
                _ => RasterMonitorMode.Color
            };
        });
    }

    partial void OnShowVicBorderChanged(bool value)
    {
        RunBatchUpdate(() =>
        {
            BorderHorizontalPixels = value ? 16 : 0;
            BorderVerticalPixels = value ? 12 : 0;
        });
    }

    protected override void ApplyMachineDefaults()
    {
        ShowVicBorder = true;
        Columns = 40;
        Rows = 25;
        TargetAspectX = 4.0;
        TargetAspectY = 3.0;
        BorderHorizontalPixels = 16;
        BorderVerticalPixels = 12;
        SelectedFont = FindFont("c64-petscii-8x8");
        SelectedColorScheme = TerminalColorSchemes.C64Blue;
        SelectedMonitorMode = RasterMonitorMode.Color;
        SelectedScene = TerminalDemoScene.SystemBootBanner;
        CustomText = "    **** COMMODORE 64 BASIC V2 ****\n\n 64K RAM SYSTEM  38911 BASIC BYTES FREE\n\nREADY.\nLOAD\"*\",8,1\n";
    }
}
