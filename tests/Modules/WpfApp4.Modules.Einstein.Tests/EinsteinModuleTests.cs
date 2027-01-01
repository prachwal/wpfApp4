using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using Moq;
using WpfApp4.Modules.Einstein;
using WpfApp4.Modules.Einstein.Services;
using WpfApp4.Modules.Einstein.ViewModels;
using WpfApp4.Services;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Modules.Einstein.Tests;

public class EinsteinModuleTests
{
    [Fact]
    public void DiskMountAndLegacyCartridgeStateRestore()
    {
        var localization = new Mock<ILocalizationService>();
        string path = Path.GetTempFileName();
        try
        {
            byte[] disk = new byte[512];
            Encoding.ASCII.GetBytes("MV - CPC").CopyTo(disk, 0);
            disk[0x30] = 1;
            disk[0x31] = 1;
            disk[0x33] = 1;
            Encoding.ASCII.GetBytes("Track-Info").CopyTo(disk, 256);
            File.WriteAllBytes(path, disk);
            using var session = new EinsteinEmulatorSession(localization.Object);
            Assert.True(session.InsertDisk(path, 0));
            JsonObject state = JsonNode.Parse(session.SaveState())!.AsObject();
            state["CartridgePath"] = state["DiskPath"]?.DeepClone();
            state["CartridgeImage"] = state["DiskImage"]?.DeepClone();
            state.Remove("DiskPath");
            state.Remove("DiskImage");
            Assert.True(session.EjectDisk(0));
            session.LoadState(Encoding.UTF8.GetBytes(state.ToJsonString()));
            Assert.Equal(path, session.DiskPath(0));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ModuleMetadataTest()
    {
        var module = new EinsteinModule();
        Assert.Equal(EinsteinModule.ModuleId, module.Presentation.Id);
        Assert.Equal("Tatung Einstein", module.Name);
        Assert.Equal(80, module.Presentation.Order);
    }

    [Fact]
    public void ViewModelAndSessionTest()
    {
        var locMock = new Mock<ILocalizationService>();
        locMock.SetupGet(l => l.CurrentCulture).Returns(CultureInfo.InvariantCulture);
        locMock.Setup(l => l.GetString(It.IsAny<string>())).Returns((string k) => k);

        using var session = new EinsteinEmulatorSession(locMock.Object);
        var settings = new StubSettings();

        using var vm = new EinsteinViewModel(session, settings, locMock.Object);
        Assert.Equal(EinsteinModule.ModuleId, vm.MachineId);
        Assert.False(vm.IsDiskInserted);
        Assert.Equal("Einstein_NoDisk", vm.DiskName);
        Assert.Null(vm.MediaError);
        Assert.NotNull(vm.BrowseDiskCommand);
        Assert.NotNull(vm.EjectDisk0Command);

        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.False(vm.InsertDisk("nonexistent.dsk"));
        Assert.Contains(nameof(EinsteinViewModel.IsDiskInserted), changed);
        Assert.Contains(nameof(EinsteinViewModel.DiskName), changed);
        Assert.Contains(nameof(EinsteinViewModel.MediaError), changed);
    }

    [Fact]
    public void MultiGamepadPortsRouteSimultaneouslyAndPreserveRemoteInput()
    {
        var locMock = new Mock<ILocalizationService>();
        locMock.SetupGet(l => l.CurrentCulture).Returns(CultureInfo.InvariantCulture);
        locMock.Setup(l => l.GetString(It.IsAny<string>())).Returns((string k) => k);

        var settings = new StubSettings();
        settings.Current.ControllerPortAssignments[EinsteinModule.ModuleId] =
        [
            new GamepadPortAssignment(1, 0),
            new GamepadPortAssignment(2, 1)
        ];
        var gamepad = new FakeGamepadInputService();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using var session = new EinsteinEmulatorSession(locMock.Object);
        using var vm = new EinsteinViewModel(session, settings, locMock.Object, gamepadInputService: gamepad);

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

    private sealed class StubSettings : IUserSettingsService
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
}
