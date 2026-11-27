using System.ComponentModel;
using System.Globalization;
using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.Modules.RasterDisplay.Services;
using WpfApp4.RasterDisplay;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.RasterDisplay.Tests;

public sealed class RasterDisplayViewModelTests
{
    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;

        public string this[string key] => key;

        public event EventHandler<CultureInfo>? LanguageChanged
        {
            add { }
            remove { }
        }

        public event PropertyChangedEventHandler? PropertyChanged
        {
            add { }
            remove { }
        }

        public string GetString(string key) => key;

        public string Format(string key, params object[] args) => key;

        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();

        public void SetLanguage(string cultureName)
        {
        }
    }

    private sealed class StubPopOutWindowService : IRasterPopOutWindowService
    {
        public bool IsOpen { get; private set; }

        public int OpenCount { get; private set; }

        public int CloseCount { get; private set; }

        public event EventHandler? WindowClosed;

        public void OpenOrActivate(RasterDisplayViewModel viewModel)
        {
            OpenCount++;
            IsOpen = true;
        }

        public void Close()
        {
            if (IsOpen)
            {
                IsOpen = false;
                CloseCount++;
                WindowClosed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    [Fact]
    public void SelectingPreset_UpdatesSurfaceConfigAndGeometrySummary()
    {
        TripleBufferedRasterSurface surface = new();
        StubPopOutWindowService popOut = new();
        using RasterDisplayViewModel vm = new(surface, new StubLocalizationService(), popOut);

        vm.SelectedPreset = RasterDisplayPresets.NesNtsc;

        Assert.Equal(256, surface.Config.Width);
        Assert.Equal(240, surface.Config.Height);
        Assert.Equal(8.0, surface.Config.PixelAspectX);
        Assert.Equal(7.0, surface.Config.PixelAspectY);
        Assert.Equal(RasterTestPattern.PaletteCycleIndexed8, vm.SelectedTestPattern);
        Assert.Contains("256×240", vm.GeometrySummaryText, StringComparison.Ordinal);
        Assert.True(surface.FrameVersion > 0);
    }

    [Fact]
    public void ApplyConfig_RejectsInvalidResolutionAndSetsValidationMessage()
    {
        TripleBufferedRasterSurface surface = new();
        using RasterDisplayViewModel vm = new(surface, new StubLocalizationService(), new StubPopOutWindowService());

        int originalWidth = surface.Config.Width;
        vm.ResolutionWidth = 0;
        vm.ApplyConfigCommand.Execute(null);

        Assert.Equal(originalWidth, surface.Config.Width);
        Assert.False(string.IsNullOrWhiteSpace(vm.ValidationMessage));
    }

    [Fact]
    public void TogglePopOutAndStepFrame_WorkWithoutSpawningRealWindow()
    {
        TripleBufferedRasterSurface surface = new();
        StubPopOutWindowService popOut = new();
        using RasterDisplayViewModel vm = new(surface, new StubLocalizationService(), popOut);

        vm.StepFrameCommand.Execute(null);
        Assert.Equal(1, surface.FrameVersion);

        vm.TogglePopOutWindowCommand.Execute(null);
        Assert.True(vm.IsPopOutOpen);
        Assert.Equal(1, popOut.OpenCount);

        vm.TogglePopOutWindowCommand.Execute(null);
        Assert.False(vm.IsPopOutOpen);
        Assert.Equal(1, popOut.CloseCount);
    }

    [Fact]
    public void SwitchingPresets_PairsEachDisplayPresetWithMatchingBinaryGlyphFontAndPalette()
    {
        TripleBufferedRasterSurface surface = new();
        using RasterDisplayViewModel vm = new(surface, new StubLocalizationService(), new StubPopOutWindowService());

        vm.ActiveDemoTabIndex = 1;

        vm.SelectedPreset = RasterDisplayPresets.C64Pal;
        Assert.Equal("c64-petscii-8x8", vm.SelectedGlyphFont?.Id);
        Assert.Equal("c64-blue", vm.SelectedColorScheme?.Id);

        vm.SelectedPreset = RasterDisplayPresets.CgaHiRes;
        Assert.Equal("ibm-cga-8x8", vm.SelectedGlyphFont?.Id);
        Assert.Equal("vga-dos", vm.SelectedColorScheme?.Id);
        Assert.Equal(640, surface.Config.Width);
        Assert.Equal(200, surface.Config.Height);

        vm.SelectedPreset = RasterDisplayPresets.IbmVgaText;
        Assert.Equal("ibm-vga-8x16", vm.SelectedGlyphFont?.Id);
        Assert.Equal(640, surface.Config.Width);
        Assert.Equal(400, surface.Config.Height);

        vm.SelectedPreset = RasterDisplayPresets.AmigaPalLoRes;
        Assert.Equal("linux-psf-8x16", vm.SelectedGlyphFont?.Id);
        Assert.Equal("green-crt", vm.SelectedColorScheme?.Id);

        vm.SelectedPreset = RasterDisplayPresets.NesNtsc;
        Assert.Equal("zx-spectrum-8x8", vm.SelectedGlyphFont?.Id);
        Assert.Equal("zx-spectrum", vm.SelectedColorScheme?.Id);

        vm.SelectedPreset = RasterDisplayPresets.DecVt100;
        Assert.Equal(RasterMonitorMode.MonochromeGreen, surface.Config.MonitorMode);

        vm.SelectedPreset = RasterDisplayPresets.IbmMdaHercules;
        Assert.Equal(RasterMonitorMode.MonochromeAmber, surface.Config.MonitorMode);

        vm.SelectedPreset = RasterDisplayPresets.Apple1;
        Assert.Equal(RasterMonitorMode.MonochromeWhite, surface.Config.MonitorMode);
        Assert.Equal(40, vm.TerminalColumns);
        Assert.Equal(24, vm.TerminalRows);

        // Switching grid preset to 80x25 with IBM VGA 8x16 derives 640x400 keeping exact 4:3
        vm.SelectedPreset = RasterDisplayPresets.IbmVgaText;
        vm.SetTerminalGridPresetCommand.Execute("80x25");
        Assert.Equal(80, vm.TerminalColumns);
        Assert.Equal(25, vm.TerminalRows);
        Assert.Equal(640, surface.Config.Width);
        Assert.Equal(400, surface.Config.Height);
        Assert.Equal(4.0 / 3.0, surface.Config.DisplayAspectRatio, precision: 5);

        // ZX Spectrum: 32x24, 256x192, PAR 1:1 -> 4:3 with zx-spectrum-8x8
        vm.SelectedPreset = RasterDisplayPresets.ZxSpectrum;
        Assert.Equal("zx-spectrum-8x8", vm.SelectedGlyphFont?.Id);
        Assert.Equal(32, vm.TerminalColumns);
        Assert.Equal(24, vm.TerminalRows);
        Assert.Equal(256, surface.Config.Width);
        Assert.Equal(192, surface.Config.Height);
        Assert.Equal(4.0 / 3.0, surface.Config.DisplayAspectRatio, precision: 5);

        // Amstrad CPC Mode 0 / 1 / 2 switcher (all 4:3 with amstrad-cpc-8x8)
        vm.SetAmstradModeCommand.Execute("0");
        Assert.Equal(0, vm.AmstradCpcMode);
        Assert.Equal("amstrad-cpc-8x8", vm.SelectedGlyphFont?.Id);
        Assert.Equal(20, vm.TerminalColumns);
        Assert.Equal(25, vm.TerminalRows);
        Assert.Equal(160, surface.Config.Width);
        Assert.Equal(200, surface.Config.Height);
        Assert.Equal(4.0 / 3.0, surface.Config.DisplayAspectRatio, precision: 5);

        vm.SetAmstradModeCommand.Execute("1");
        Assert.Equal(40, vm.TerminalColumns);
        Assert.Equal(320, surface.Config.Width);
        Assert.Equal(200, surface.Config.Height);
        Assert.Equal(4.0 / 3.0, surface.Config.DisplayAspectRatio, precision: 5);

        vm.SetAmstradModeCommand.Execute("2");
        Assert.Equal(80, vm.TerminalColumns);
        Assert.Equal(640, surface.Config.Width);
        Assert.Equal(200, surface.Config.Height);
        Assert.Equal(4.0 / 3.0, surface.Config.DisplayAspectRatio, precision: 5);

        // Kaypro 10 CP/M: 80x24, 640x384, Green P31, kaypro10-8x16
        vm.SelectedPreset = RasterDisplayPresets.Kaypro10;
        Assert.Equal("kaypro10-8x16", vm.SelectedGlyphFont?.Id);
        Assert.Equal(RasterMonitorMode.MonochromeGreen, surface.Config.MonitorMode);
        Assert.Equal(80, vm.TerminalColumns);
        Assert.Equal(24, vm.TerminalRows);
        Assert.Equal(640, surface.Config.Width);
        Assert.Equal(384, surface.Config.Height);
        Assert.Equal(4.0 / 3.0, surface.Config.DisplayAspectRatio, precision: 5);
    }
}
