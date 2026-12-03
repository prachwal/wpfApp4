using System.ComponentModel;
using System.Globalization;
using WpfApp4.Modules.RasterDisplay.Rendering;
using WpfApp4.Modules.RasterDisplay.Services;
using WpfApp4.RasterDisplay;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using WpfApp4.ViewModels.Machines;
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
    public void SwitchingTextMachines_ReloadsUniqueConfigAndUpdatesSurfaceAutomatically()
    {
        TripleBufferedRasterSurface surface = new();
        using RasterDisplayViewModel vm = new(surface, new StubLocalizationService(), new StubPopOutWindowService());

        Assert.Equal(7, vm.TextMachines.Count);
        vm.ActiveDemoTabIndex = 1;

        // Fonty i ROM-y znaków leżą tylko lokalnie w roms/.
        string[] requiredFonts =
        [
            "amstrad-cpc-8x8", "c64-petscii-8x8", "zx-spectrum-8x8", "ibm-vga-8x16", "ibm-cga-8x8", "ibm-mda-8x14",
        ];
        if (!requiredFonts.All(id => vm.GlyphFonts.Any(f => f.Id == id)))
        {
            return;
        }

        // 1. Amstrad CPC: Mode 0 / 1 / 2 + GT65 green monitor
        AmstradCpcMachineViewModel cpc = Assert.IsType<AmstradCpcMachineViewModel>(
            vm.TextMachines.Single(m => m.MachineId == "amstrad-cpc"));
        vm.SelectedTextMachine = cpc;
        Assert.Equal("amstrad-cpc-8x8", cpc.SelectedFont?.Id);
        Assert.Equal(320, surface.Config.Width);
        Assert.Equal(200, surface.Config.Height);

        cpc.SetVideoModeCommand.Execute("0");
        Assert.Equal(20, cpc.Columns);
        Assert.Equal(160, surface.Config.Width);
        Assert.Equal(4.0 / 3.0, surface.Config.DisplayAspectRatio, precision: 5);

        cpc.SetVideoModeCommand.Execute("2");
        Assert.Equal(80, cpc.Columns);
        Assert.Equal(640, surface.Config.Width);

        cpc.UseGreenMonitorGt65 = true;
        Assert.Equal(RasterMonitorMode.MonochromeGreen, surface.Config.MonitorMode);

        // 2. Commodore 64: VIC-II border + PETSCII font
        Commodore64MachineViewModel c64 = Assert.IsType<Commodore64MachineViewModel>(
            vm.TextMachines.Single(m => m.MachineId == "c64-pal"));
        vm.SelectedTextMachine = c64;
        Assert.Equal("c64-petscii-8x8", c64.SelectedFont?.Id);
        Assert.Equal(352, surface.Config.Width); // 320 + 16*2 VIC-II border
        Assert.Equal(224, surface.Config.Height); // 200 + 12*2 VIC-II border

        // 3. ZX Spectrum: 32x24 ULA
        ZxSpectrumMachineViewModel zx = Assert.IsType<ZxSpectrumMachineViewModel>(
            vm.TextMachines.Single(m => m.MachineId == "zx-spectrum"));
        vm.SelectedTextMachine = zx;
        Assert.Equal("zx-spectrum-8x8", zx.SelectedFont?.Id);
        Assert.Equal(32, zx.Columns);
        Assert.Equal(24, zx.Rows);

        // 4. IBM PC: adapter switching (VGA 80x25 -> CGA 80x25 -> MDA 80x25 Amber)
        IbmPcTextMachineViewModel pc = Assert.IsType<IbmPcTextMachineViewModel>(
            vm.TextMachines.Single(m => m.MachineId == "ibm-pc"));
        vm.SelectedTextMachine = pc;
        Assert.Equal(640, surface.Config.Width);
        Assert.Equal(400, surface.Config.Height);

        pc.SelectAdapterCommand.Execute("Cga80x25");
        Assert.Equal("ibm-cga-8x8", pc.SelectedFont?.Id);
        Assert.Equal(640, surface.Config.Width);
        Assert.Equal(200, surface.Config.Height);

        pc.SelectAdapterCommand.Execute("MdaHercules80x25");
        Assert.Equal("ibm-mda-8x14", pc.SelectedFont?.Id);
        Assert.Equal(RasterMonitorMode.MonochromeAmber, surface.Config.MonitorMode);
        Assert.Equal(640, surface.Config.Width);
        Assert.Equal(350, surface.Config.Height);

        // 5. DEC VT100: 80 -> 132 DECCOLM
        DecVt100MachineViewModel vt = Assert.IsType<DecVt100MachineViewModel>(
            vm.TextMachines.Single(m => m.MachineId == "dec-vt100"));
        vm.SelectedTextMachine = vt;
        Assert.Equal(800, surface.Config.Width);
        Assert.Equal(240, surface.Config.Height);
        vt.SetColumnModeCommand.Execute("132");
        Assert.Equal(132, vt.Columns);
        Assert.Equal(1320, surface.Config.Width);
        Assert.Equal(4.0 / 3.0, surface.Config.DisplayAspectRatio, precision: 5);

        // 6. Kaypro 10: 24 -> 25 status line
        Kaypro10MachineViewModel kaypro = Assert.IsType<Kaypro10MachineViewModel>(
            vm.TextMachines.Single(m => m.MachineId == "kaypro-10"));
        vm.SelectedTextMachine = kaypro;
        Assert.Equal(640, surface.Config.Width);
        Assert.Equal(384, surface.Config.Height);
        kaypro.ShowStatusLine25 = true;
        Assert.Equal(25, kaypro.Rows);
        Assert.Equal(400, surface.Config.Height);

        // 7. Apple I: 40x24 Signetics 2513 B&W
        Apple1MachineViewModel apple1 = Assert.IsType<Apple1MachineViewModel>(
            vm.TextMachines.Single(m => m.MachineId == "apple-1"));
        vm.SelectedTextMachine = apple1;
        Assert.Equal(280, surface.Config.Width);
        Assert.Equal(192, surface.Config.Height);
        Assert.Equal(RasterMonitorMode.MonochromeWhite, surface.Config.MonitorMode);
    }

    [Fact]
    public void RasterController_SetsPatternFilterCrtAndPacingOnTheViewModelAndSurface()
    {
        TripleBufferedRasterSurface surface = new();
        using RasterDisplayViewModel vm = new(surface, new StubLocalizationService(), new StubPopOutWindowService());

        SetThroughController(vm, c =>
        {
            c.Pattern = RasterTestPattern.ScrollingBars;
            c.FilterMode = RasterFilterMode.SharpBilinear;
            c.CrtStrength = 40;
            c.RefreshMode = RasterRefreshMode.Unlimited;
            c.FrameRateLimit = 24;
            c.DelayFrames = 5;
        });

        Assert.Equal(RasterTestPattern.ScrollingBars, vm.SelectedTestPattern);
        Assert.Equal(RasterFilterMode.SharpBilinear, surface.Config.FilterMode);
        Assert.Equal(40, surface.Config.CrtStrength);
        Assert.Equal(RasterRefreshMode.Unlimited, vm.RefreshMode);
        Assert.Equal(24, vm.FrameRateLimit);
        Assert.Equal(5, vm.DelayFrames);
    }

    [Fact]
    public void RasterController_RendererDefaultsToManaged_AndShaderWithAnotherFilterReportsTheFallback()
    {
        TripleBufferedRasterSurface surface = new();
        using RasterDisplayViewModel vm = new(surface, new StubLocalizationService(), new StubPopOutWindowService());

        Assert.Equal(RasterRendererMode.Managed, vm.Renderer);
        Assert.Equal(RasterRendererMode.Managed, surface.Config.Renderer);

        SetThroughController(vm, c =>
        {
            c.FilterMode = RasterFilterMode.NearestNeighbor;
            c.Renderer = RasterRendererMode.Shader;
        });

        Assert.Equal(RasterRendererMode.Shader, surface.Config.Renderer);
        Assert.Equal(RasterRendererMode.Managed, vm.ActiveRenderer);
        Assert.Equal(RasterRendererReason.FilterNotSharpBilinear, vm.RendererReason);
    }

    [Fact]
    public void RasterController_PlayAndHaltToggleRunning()
    {
        TripleBufferedRasterSurface surface = new();
        using RasterDisplayViewModel vm = new(surface, new StubLocalizationService(), new StubPopOutWindowService());

        SetThroughController(vm, c => c.Play());
        Assert.True(vm.IsRunning);

        SetThroughController(vm, c => c.Halt());
        Assert.False(vm.IsRunning);
    }

    // The controller is the interface the MCP host uses; the helper takes it as a parameter.
    private static void SetThroughController(RasterDisplayViewModel viewModel, Action<IRasterDisplayController> change) =>
        change(viewModel);
}
