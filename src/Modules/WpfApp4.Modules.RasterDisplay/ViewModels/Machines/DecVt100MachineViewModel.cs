using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Modules.RasterDisplay.Terminal;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Machines;

public sealed partial class DecVt100MachineViewModel : TextMachineConfigViewModelBase
{
    public DecVt100MachineViewModel(
        ILocalizationService localizationService,
        IReadOnlyList<RasterGlyphFont> availableFonts)
        : base(localizationService, availableFonts)
    {
        InitializeDefaults();
    }

    public override string MachineId => "dec-vt100";

    public override string DisplayName => "DEC VT100 Video Terminal";

    public override string HardwareSummary => "Intel 8080 • 23-018E2 ROM (10×10) • 80/132 col";

    [ObservableProperty]
    public partial bool Is132ColumnMode { get; set; }

    [RelayCommand]
    private void SetColumnMode(string? colsText)
    {
        bool wide = string.Equals(colsText, "132", StringComparison.Ordinal);
        RunBatchUpdate(() =>
        {
            Is132ColumnMode = wide;
            Columns = wide ? 132 : 80;
            Rows = 24;
        });
    }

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

    protected override void ApplyMachineDefaults()
    {
        Is132ColumnMode = false;
        Columns = 80;
        Rows = 24;
        TargetAspectX = 4.0;
        TargetAspectY = 3.0;
        BorderHorizontalPixels = 0;
        BorderVerticalPixels = 0;
        SelectedFont = FindFont("dec-vt100-10x10", "linux-psf-8x16");
        SelectedColorScheme = TerminalColorSchemes.VgaDos;
        SelectedMonitorMode = RasterMonitorMode.MonochromeGreen;
        SelectedScene = TerminalDemoScene.SystemBootBanner;
        CustomText = "DEC VT100 TERMINAL READY\nBAUD: 9600 8N1  DECCOLM: 80\n\nlogin: operator\n$ uname -a\n";
    }
}
