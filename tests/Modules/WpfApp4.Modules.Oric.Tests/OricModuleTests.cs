using System.ComponentModel;
using System.Globalization;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Oric.Services;
using WpfApp4.Modules.Oric.ViewModels;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Oric.Tests;

public class OricModuleTests
{
    private sealed class StubLocalizationService : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;
        public string this[string key] => key;
#pragma warning disable CS0067
        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler<CultureInfo>? LanguageChanged;
#pragma warning restore CS0067
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => string.Format(CultureInfo.InvariantCulture, key, args);
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }

    private sealed class StubSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            SettingsChanged?.Invoke(this, Current);
            return Task.CompletedTask;
        }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            Current = updater(Current);
            SettingsChanged?.Invoke(this, Current);
            return Task.FromResult(Current);
        }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
        {
            Current = UserSettings.CreateDefault(AppTheme.System);
            return Task.FromResult(Current);
        }
    }

    [Fact]
    public void OricModuleHasCorrectIdAndOrder()
    {
        var module = new OricModule();
        Assert.Equal("oric", OricModule.ModuleId);
        Assert.Equal("oric", module.Presentation.Id);
        Assert.Equal("Nav_Oric", module.Presentation.NavigationLabelKey);
        Assert.Equal(83, module.Presentation.Order);
    }

    [Fact]
    public void OricSessionSupportsProfilesSaveStateAndDebugger()
    {
        using var session = new OricEmulatorSession(new StubLocalizationService());

        Assert.Equal(240, session.FrameWidth);
        Assert.Equal(224, session.FrameHeight);
        Assert.Equal(50, session.FramesPerSecond);
        Assert.Equal("MOS 6502", session.CpuArchitecture);
        Assert.Equal(["oric-atmos", "oric-1"], session.AvailableProfileIds);
        Assert.Equal("oric-atmos", session.SelectedProfileId);

        Assert.False(session.StepFrame());
        Assert.NotEmpty(session.ReadRegisters());
        Assert.NotNull(session.ReadScreenText());

        string disasm = session.DisassembleAt(0xF000, 3);
        Assert.Contains("CLI", disasm);

        Assert.True(session.SelectProfile("oric-1"));
        Assert.Equal("oric-1", session.SelectedProfileId);
        Assert.NotNull(session.ReadScreenText());

        byte[] saved = session.SaveState();
        Assert.True(session.SelectProfile("oric-atmos"));
        session.LoadState(saved);
        Assert.Equal("oric-1", session.SelectedProfileId);
    }

    [Fact]
    public void OricViewModelExposesCartridgeDiskAndTapeCommands()
    {
        var loc = new StubLocalizationService();
        using var session = new OricEmulatorSession(loc);
        using var vm = new OricViewModel(session, new StubSettingsService(), loc);

        Assert.False(vm.IsCartridgeInserted);
        Assert.Equal("Oric_NoCartridge", vm.CartridgeName);
        Assert.False(vm.IsDisk0Inserted);
        Assert.Equal("Oric_NoDisk", vm.Disk0Name);
        Assert.False(vm.IsDisk1Inserted);
        Assert.Equal("Oric_NoDisk", vm.Disk1Name);
        Assert.False(vm.IsTapeLoaded);
        Assert.Equal("Oric_NoTape", vm.TapeName);
        Assert.Null(vm.MediaError);

        Assert.NotNull(vm.BrowseCartridgeCommand);
        Assert.NotNull(vm.EjectCartridgeCommand);
        Assert.NotNull(vm.InsertDisk0Command);
        Assert.NotNull(vm.EjectDisk0Command);
        Assert.NotNull(vm.InsertDisk1Command);
        Assert.NotNull(vm.EjectDisk1Command);
        Assert.NotNull(vm.BrowseTapeCommand);
        Assert.NotNull(vm.ControlTapeCommand);

        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.False(vm.InsertDisk("nonexistent.dsk", 0));
        Assert.Contains(nameof(OricViewModel.IsDisk0Inserted), changed);
        Assert.Contains(nameof(OricViewModel.Disk0Name), changed);
        Assert.Contains(nameof(OricViewModel.MediaError), changed);
    }

    [Fact]
    public void MultiGamepadPortsRouteSimultaneouslyAndPreserveRemoteInput()
    {
        var loc = new StubLocalizationService();
        var settings = new StubSettingsService();
        settings.Current.ControllerPortAssignments[OricModule.ModuleId] =
        [
            new GamepadPortAssignment(1, 0),
            new GamepadPortAssignment(2, 1)
        ];
        var gamepad = new FakeGamepadInputService();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using var session = new OricEmulatorSession(loc);
        using var vm = new OricViewModel(session, settings, loc, gamepadInputService: gamepad);

        Assert.True(vm.SetJoystick(2, up: false, down: true, left: false, right: false, fire: false));
        _ = session.StepFrame();

        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystickButtons(1));
        Assert.Equal(JoystickButtons.Right | JoystickButtons.Down, session.GetJoystickButtons(2));
    }

    private sealed class FakeGamepadInputService : IGamepadInputService
    {
        public Dictionary<int, GamepadState> StatesBySlot { get; } = [];
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) =>
            StatesBySlot.TryGetValue(slotIndex, out GamepadState state)
                ? state
                : new GamepadState(false, slotIndex, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        public IReadOnlyList<int> GetConnectedSlots() => [.. StatesBySlot.Where(kv => kv.Value.IsConnected).Select(kv => kv.Key)];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
    }
}
