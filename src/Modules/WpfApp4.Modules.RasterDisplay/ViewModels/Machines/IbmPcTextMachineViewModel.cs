using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Modules.RasterDisplay.Terminal;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Machines;

public enum IbmPcVideoAdapter
{
    Vga80x25 = 0,
    Cga80x25 = 1,
    MdaHercules80x25 = 2,
    Cga40x25 = 3
}

public sealed partial class IbmPcTextMachineViewModel : TextMachineConfigViewModelBase
{
    public IbmPcTextMachineViewModel(
        ILocalizationService localizationService,
        IReadOnlyList<RasterGlyphFont> availableFonts)
        : base(localizationService, availableFonts)
    {
        InitializeDefaults();
    }

    public override string MachineId => "ibm-pc";

    public override string DisplayName => "IBM PC (CGA / MDA / VGA)";

    public override string HardwareSummary => "8088 / 80286 • Motorola 6845 / VGA • CP437";

    [ObservableProperty]
    public partial IbmPcVideoAdapter VideoAdapter { get; set; } = IbmPcVideoAdapter.Vga80x25;

    [RelayCommand]
    private void SelectAdapter(string? adapterName)
    {
        if (!Enum.TryParse(adapterName, ignoreCase: true, out IbmPcVideoAdapter adapter))
        {
            return;
        }

        RunBatchUpdate(() => ApplyAdapter(adapter));
    }

    private void ApplyAdapter(IbmPcVideoAdapter adapter)
    {
        VideoAdapter = adapter;
        switch (adapter)
        {
            case IbmPcVideoAdapter.Cga80x25:
                Columns = 80;
                Rows = 25;
                SelectedFont = FindFont("ibm-cga-8x8", "ibm-bios-8x8");
                SelectedMonitorMode = RasterMonitorMode.Color;
                SelectedColorScheme = TerminalColorSchemes.VgaDos;
                break;

            case IbmPcVideoAdapter.MdaHercules80x25:
                Columns = 80;
                Rows = 25;
                SelectedFont = FindFont("ibm-mda-8x14", "ibm-vga-8x16");
                SelectedMonitorMode = RasterMonitorMode.MonochromeAmber;
                SelectedColorScheme = TerminalColorSchemes.VgaDos;
                break;

            case IbmPcVideoAdapter.Cga40x25:
                Columns = 40;
                Rows = 25;
                SelectedFont = FindFont("ibm-cga-8x8", "ibm-bios-8x8");
                SelectedMonitorMode = RasterMonitorMode.Color;
                SelectedColorScheme = TerminalColorSchemes.VgaDos;
                break;

            default:
                Columns = 80;
                Rows = 25;
                SelectedFont = FindFont("ibm-vga-8x16");
                SelectedMonitorMode = RasterMonitorMode.Color;
                SelectedColorScheme = TerminalColorSchemes.VgaDos;
                break;
        }
    }

    protected override void ApplyMachineDefaults()
    {
        TargetAspectX = 4.0;
        TargetAspectY = 3.0;
        BorderHorizontalPixels = 0;
        BorderVerticalPixels = 0;
        SelectedScene = TerminalDemoScene.SystemBootBanner;
        CustomText = "IBM Personal Computer DOS Version 3.30\n(C)Copyright IBM Corp 1981-1987\n\nC:\\>DIR /W\n";
        ApplyAdapter(IbmPcVideoAdapter.Vga80x25);
    }
}
