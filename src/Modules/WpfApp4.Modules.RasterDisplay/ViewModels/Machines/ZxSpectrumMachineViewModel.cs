using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Modules.RasterDisplay.Terminal;
using WpfApp4.RasterDisplay;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.ViewModels.Machines;

public sealed partial class ZxSpectrumMachineViewModel : TextMachineConfigViewModelBase
{
    public ZxSpectrumMachineViewModel(
        ILocalizationService localizationService,
        IReadOnlyList<RasterGlyphFont> availableFonts)
        : base(localizationService, availableFonts)
    {
        InitializeDefaults();
    }

    public override string MachineId => "zx-spectrum";

    public override string DisplayName => "Sinclair ZX Spectrum 48K / 128K";

    public override string HardwareSummary => "Z80A 3.5 MHz • ULA • 32×24 (256×192, PAR 1:1)";

    [ObservableProperty]
    public partial bool ShowUlaBorder { get; set; } = true;

    [RelayCommand]
    private void SetBorderInk(string? border)
    {
        uint borderColor = border switch
        {
            "white" => 0xFFE8E8E8u,
            "cyan" => 0xFF00D0D0u,
            "black" => 0xFF101010u,
            _ => 0xFFC0C0C0u
        };

        RunBatchUpdate(() =>
        {
            SelectedColorScheme = TerminalColorSchemes.ZxSpectrum with { Border = borderColor };
        });
    }

    partial void OnShowUlaBorderChanged(bool value)
    {
        RunBatchUpdate(() =>
        {
            BorderHorizontalPixels = value ? 12 : 0;
            BorderVerticalPixels = value ? 10 : 0;
        });
    }

    protected override void ApplyMachineDefaults()
    {
        ShowUlaBorder = true;
        Columns = 32;
        Rows = 24;
        TargetAspectX = 4.0;
        TargetAspectY = 3.0;
        BorderHorizontalPixels = 12;
        BorderVerticalPixels = 10;
        SelectedFont = FindFont("zx-spectrum-8x8");
        SelectedColorScheme = TerminalColorSchemes.ZxSpectrum;
        SelectedMonitorMode = RasterMonitorMode.Color;
        SelectedScene = TerminalDemoScene.SystemBootBanner;
        CustomText = "(C) 1982 Sinclair Research Ltd\n\n10 BORDER 7: PAPER 7: INK 0\n20 PRINT \"ZX SPECTRUM 48K\"\n30 GOTO 20\n";
    }
}
