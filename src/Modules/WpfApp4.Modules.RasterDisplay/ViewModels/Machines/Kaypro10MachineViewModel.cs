using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Modules.RasterDisplay.Terminal;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Machines;

public sealed partial class Kaypro10MachineViewModel : TextMachineConfigViewModelBase
{
    public Kaypro10MachineViewModel(
        ILocalizationService localizationService,
        IReadOnlyList<RasterGlyphFont> availableFonts)
        : base(localizationService, availableFonts)
    {
        InitializeDefaults();
    }

    public override string MachineId => "kaypro-10";

    public override string DisplayName => "Kaypro 10 (CP/M 2.2)";

    public override string HardwareSummary => "Z80A 4 MHz • 80×24 Green P31 • ADM-3A";

    [ObservableProperty]
    public partial bool ShowStatusLine25 { get; set; }

    [RelayCommand]
    private void SetPhosphor(string? phosphor)
    {
        RunBatchUpdate(() =>
        {
            SelectedMonitorMode = phosphor switch
            {
                "amber" => RasterMonitorMode.MonochromeAmber,
                "white" => RasterMonitorMode.MonochromeWhite,
                _ => RasterMonitorMode.MonochromeGreen
            };
        });
    }

    partial void OnShowStatusLine25Changed(bool value)
    {
        RunBatchUpdate(() =>
        {
            Rows = value ? 25 : 24;
        });
    }

    protected override void ApplyMachineDefaults()
    {
        ShowStatusLine25 = false;
        Columns = 80;
        Rows = 24;
        TargetAspectX = 4.0;
        TargetAspectY = 3.0;
        BorderHorizontalPixels = 0;
        BorderVerticalPixels = 0;
        SelectedFont = FindFont("kaypro10-8x16", "linux-psf-8x16");
        SelectedColorScheme = TerminalColorSchemes.VgaDos;
        SelectedMonitorMode = RasterMonitorMode.MonochromeGreen;
        SelectedScene = TerminalDemoScene.SystemBootBanner;
        CustomText = "KAYPRO 10  64K CP/M VERSION 2.2\n10MB HARD DISK READY\n\nA0>STAT *.*\n";
    }
}
