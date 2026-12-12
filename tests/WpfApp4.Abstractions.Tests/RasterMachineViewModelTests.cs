using System.ComponentModel;
using System.Globalization;
using WpfApp4.Configuration;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class RasterMachineViewModelTests
{
    [Fact]
    public void IsDisplayToolbarExpanded_TogglesAndRaisesPropertyChanged()
    {
        using TestRasterMachineViewModel vm = new();
        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.False(vm.IsDisplayToolbarExpanded);

        vm.IsDisplayToolbarExpanded = true;

        Assert.True(vm.IsDisplayToolbarExpanded);
        Assert.Contains(nameof(RasterMachineViewModel.IsDisplayToolbarExpanded), changed);
    }

    [Fact]
    public void ResetDisplayOptionsCommand_ResetsCrtBleedAndSaturation()
    {
        using TestRasterMachineViewModel vm = new();
        vm.CrtStrength = 50;
        vm.ColorBleed = 25;
        vm.Saturation = 140;
        vm.PhosphorDecay = 65;
        vm.CrtCurvature = 40;
        vm.CrtGlow = 30;

        vm.ResetDisplayOptionsCommand.Execute(null);

        Assert.Equal(0, vm.CrtStrength);
        Assert.Equal(0, vm.ColorBleed);
        Assert.Equal(CrtColorFilter.NeutralSaturation, vm.Saturation);
        Assert.Equal(0, vm.PhosphorDecay);
        Assert.Equal(0, vm.CrtCurvature);
        Assert.Equal(0, vm.CrtGlow);
    }

    [Fact]
    public void DebuggerWithoutRegisterWrites_StaysReadOnly()
    {
        using TestRasterMachineViewModel vm = new();

        Assert.False(vm.CanWriteRegisters);
        Assert.Throws<NotSupportedException>(() => vm.SetRegister("A", 1));
    }

    [Fact]
    public void LayoutAndRecordingDefaults_HaveExpectedValues()
    {
        using TestRasterMachineViewModel vm = new();

        Assert.False(vm.HasWavRecording);
        Assert.True(vm.UseRightPanelScrollViewer);
        Assert.Equal(440, vm.RightPanelMaxWidth);
        Assert.True(vm.ShowCommandInput);
        Assert.False(vm.IsScreenExpanded);
        Assert.Equal("Paused", vm.PerformanceState);
        Assert.Equal("Emulator_PerfPaused", vm.PerformanceBadgeText);
    }

    [Fact]
    public void ToggleScreenExpandedCommand_TogglesIsScreenExpandedAndRaisesPropertyChanged()
    {
        using TestRasterMachineViewModel vm = new();
        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.ToggleScreenExpandedCommand.Execute(null);
        Assert.True(vm.IsScreenExpanded);
        Assert.Contains(nameof(RasterMachineViewModel.IsScreenExpanded), changed);

        vm.ToggleScreenExpandedCommand.Execute(null);
        Assert.False(vm.IsScreenExpanded);
    }

    [Fact]
    public void PerformanceBadge_TracksPausedFullSlowAndUnlimitedStates()
    {
        using TestRasterMachineViewModel vm = new();
        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal("Paused", vm.PerformanceState);
        Assert.Equal("Emulator_PerfPaused", vm.PerformanceBadgeText);

        Assert.True(vm.Start());
        vm.SimulateTelemetry(1_000_000, 60.0);
        Assert.Equal("Full", vm.PerformanceState);
        Assert.Equal("100%", vm.PerformanceBadgeText);

        vm.SimulateTelemetry(1_500_000, 45.0);
        Assert.Equal("Slow", vm.PerformanceState);
        Assert.Equal("75%", vm.PerformanceBadgeText);

        changed.Clear();
        vm.IsUnlimitedSpeed = true;
        Assert.Contains(nameof(RasterMachineViewModel.IsUnlimitedSpeed), changed);
        Assert.Equal("Unlimited", vm.PerformanceState);
        Assert.Equal("75% MAX", vm.PerformanceBadgeText);

        vm.IsUnlimitedSpeed = false;
        Assert.Equal("Slow", vm.PerformanceState);
        Assert.Equal("75%", vm.PerformanceBadgeText);

        Assert.True(vm.Stop());
        Assert.Equal("Paused", vm.PerformanceState);
        Assert.Equal("Emulator_PerfPaused", vm.PerformanceBadgeText);
    }

    private sealed class TestRasterMachineViewModel()
        : RasterMachineViewModel(new FakeRasterSession(), new FakeSettings(), new FakeLoc(), "test", "Nav_Test", "0000")
    {
        public override string StateFileExtension => ".state";
        public override string InputLabel => "Input";
        public void SimulateTelemetry(long cycles, double fps) => UpdateTelemetry(cycles, fps);
    }

    private sealed class FakeRasterSession : IRasterMachineSession
    {
        private readonly EmulatorProfileInfo _profile = new("default", "Default");
        public int FrameWidth => 16;
        public int FrameHeight => 16;
        public int FramesPerSecond => 60;
        public int ClockHz => 1_000_000;
        public long TotalCycles => 0;
        public bool BreakpointHit => false;
        public IReadOnlyList<EmulatorProfileInfo> Profiles => [_profile];
        public string SelectedProfileId => _profile.Id;
        public bool SelectProfile(string profileId) => profileId == _profile.Id;
        public void PowerCycle() { }
        public void Reset() { }
        public bool StepFrame() => false;
        public void StepInstruction() { }
        public bool TypeText(string text) => true;
        public string ReadScreenText() => string.Empty;
        public bool TryRender(ref long lastVersion, Span<uint> bgra) => false;
        public byte[] SaveState() => [];
        public void LoadState(byte[] data) { }
        public bool EnsureInitialized() => true;
        public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters() => [];
        public byte[] ReadMemory(uint address, int length) => new byte[length];
        public string DisassembleAt(uint address, int instructionCount) => string.Empty;
        public bool ToggleBreakpoint(uint address) => false;
        public void ClearBreakpoints() { }
        public IReadOnlyList<uint> GetBreakpoints() => [];
    }

    private sealed class FakeSettings : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged { add { } remove { } }
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            return Task.CompletedTask;
        }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            return Task.FromResult(Current);
        }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
    }

    private sealed class FakeLoc : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }
}
