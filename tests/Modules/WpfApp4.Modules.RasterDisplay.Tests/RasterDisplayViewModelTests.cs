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
}
