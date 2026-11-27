using CommunityToolkit.Mvvm.Input;
using WpfApp4.Modules.RasterDisplay.Terminal;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Machines;

public sealed partial class Apple1MachineViewModel : TextMachineConfigViewModelBase
{
    public Apple1MachineViewModel(
        ILocalizationService localizationService,
        IReadOnlyList<RasterGlyphFont> availableFonts)
        : base(localizationService, availableFonts)
    {
        InitializeDefaults();
    }

    public override string MachineId => "apple-1";

    public override string DisplayName => "Apple I (1976)";

    public override string HardwareSummary => "MOS 6502 1 MHz • Signetics 2513 (7×8) • 40×24";

    [RelayCommand]
    private void SetPhosphor(string? phosphor)
    {
        RunBatchUpdate(() =>
        {
            SelectedMonitorMode = phosphor switch
            {
                "green" => RasterMonitorMode.MonochromeGreen,
                "amber" => RasterMonitorMode.MonochromeAmber,
                _ => RasterMonitorMode.MonochromeWhite
            };
        });
    }

    protected override void ApplyMachineDefaults()
    {
        Columns = 40;
        Rows = 24;
        TargetAspectX = 4.0;
        TargetAspectY = 3.0;
        BorderHorizontalPixels = 0;
        BorderVerticalPixels = 0;
        SelectedFont = FindFont("apple1-2513-7x8", "ibm-bios-8x8");
        SelectedColorScheme = TerminalColorSchemes.VgaDos;
        SelectedMonitorMode = RasterMonitorMode.MonochromeWhite;
        SelectedScene = TerminalDemoScene.SystemBootBanner;
        CustomText = "\\\nFF00: D8 58 A0 7F 8C 12 D0\nE000R\nAPPLE I INTEGER BASIC\n>\n";
    }
}
