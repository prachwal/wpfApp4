using System.ComponentModel;
using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.CreatiVision.Services;
using WpfApp4.Modules.CreatiVision.ViewModels;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.CreatiVision.Tests;

public sealed class CreatiVisionModuleTests
{
    private static readonly int[] ExpectedJoystickPorts = [1, 2];

    [Fact]
    public void ModuleMetadataAndDiRegistrationsAreCorrect()
    {
        CreatiVisionModule module = new();
        Assert.Equal("creativision", module.Presentation.Id);
        Assert.Equal("VTech CreatiVision", module.Name);
        Assert.Equal(78, module.Presentation.Order);
        Assert.Equal("\uE7FC", module.Presentation.Glyph);
        Assert.Equal("CRV", module.Presentation.BadgeCaption);
        Assert.Equal("Nav_CreatiVision", module.Presentation.NavigationLabelKey);

        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        IEmulatorRuntimeController runtime = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        IEmulatorCartridgeController cartridge = scope.ServiceProvider.GetRequiredService<IEmulatorCartridgeController>();
        IEmulatorJoystickController joystick = scope.ServiceProvider.GetRequiredService<IEmulatorJoystickController>();
        CreatiVisionViewModel vm = scope.ServiceProvider.GetRequiredService<CreatiVisionViewModel>();

        Assert.Equal("creativision", runtime.MachineId);
        Assert.Same(vm, runtime);
        Assert.Same(vm, cartridge);
        Assert.Same(vm, joystick);
        Assert.Equal("MOS 6502", vm.CpuArchitecture);
        Assert.Equal(".cvstate", vm.StateFileExtension);
        Assert.Equal(ExpectedJoystickPorts, vm.JoystickPorts);
    }

    [Fact]
    public void ViewModelCartridgeAndJoystickWorkCorrectly()
    {
        using CreatiVisionEmulatorSession session = new(new StubLocalization());
        using CreatiVisionViewModel vm = new(session, new StubSettings(), new StubLocalization());

        Assert.False(vm.IsCartridgeInserted);
        Assert.Equal("CreatiVision_NoCartridge", vm.CartridgeName);
        Assert.Null(vm.MediaError);
        Assert.NotNull(vm.BrowseCartridgeCommand);
        Assert.NotNull(vm.EjectCartridgeCommand);

        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.False(vm.InsertCartridge("nonexistent.rom"));
        Assert.Contains(nameof(CreatiVisionViewModel.IsCartridgeInserted), changed);
        Assert.Contains(nameof(CreatiVisionViewModel.CartridgeName), changed);
        Assert.Contains(nameof(CreatiVisionViewModel.MediaError), changed);
        Assert.False(string.IsNullOrEmpty(vm.MediaError));

        changed.Clear();
        Assert.True(vm.EjectCartridge());
        Assert.Contains(nameof(CreatiVisionViewModel.IsCartridgeInserted), changed);
        Assert.Contains(nameof(CreatiVisionViewModel.CartridgeName), changed);
        Assert.Contains(nameof(CreatiVisionViewModel.MediaError), changed);
    }

    [Fact]
    public void CassetteMountTransportAndSnapshotAreAvailableThroughRuntimeController()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.wav");
        try
        {
            File.WriteAllBytes(path,
            [
                .. "RIFF"u8, 38, 0, 0, 0, .. "WAVEfmt "u8, 16, 0, 0, 0,
                1, 0, 1, 0, 0x40, 0x1f, 0, 0, 0x40, 0x1f, 0, 0, 1, 0, 8, 0,
                .. "data"u8, 2, 0, 0, 0, 0, 255
            ]);
            using CreatiVisionEmulatorSession session = new(new StubLocalization());
            using CreatiVisionViewModel vm = new(session, new StubSettings(), new StubLocalization());
            CreatiVisionViewModel runtime = vm;

            Assert.True(runtime.LoadTape(path));
            Assert.Equal(path, runtime.GetStatus().MountedTapePath);
            File.WriteAllBytes(path, []);
            Assert.False(runtime.LoadTape(path));
            Assert.Equal(path, runtime.GetStatus().MountedTapePath);
            Assert.True(runtime.TapeControl("play"));
            Assert.Equal("playing", runtime.GetStatus().TapeState);
            byte[] state = session.SaveState();
            Assert.True(runtime.TapeControl("stop"));
            Assert.True(runtime.TapeControl("rewind"));
            Assert.True(runtime.TapeControl("eject"));
            Assert.Null(runtime.GetStatus().MountedTapePath);

            session.LoadState(state);
            Assert.Equal("playing", runtime.GetStatus().TapeState);
            Assert.Equal(path, runtime.GetStatus().MountedTapePath);
            Assert.True(runtime.TapeControl("stop"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MultiGamepadPortsRouteSimultaneouslyAndPreserveRemoteInput()
    {
        StubSettings settings = new();
        settings.Current.ControllerPortAssignments[CreatiVisionModule.ModuleId] =
        [
            new GamepadPortAssignment(1, 0),
            new GamepadPortAssignment(2, 1)
        ];
        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using CreatiVisionEmulatorSession session = new(new StubLocalization());
        using CreatiVisionViewModel vm = new(session, settings, new StubLocalization(), gamepadInputService: gamepad);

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

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => GetString(key);
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => string.Format(CurrentCulture, key, args);
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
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
