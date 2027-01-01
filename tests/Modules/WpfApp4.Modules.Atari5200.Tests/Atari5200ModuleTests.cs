using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Modules.Atari5200.Services;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Atari5200.Tests;

public sealed class Atari5200ModuleTests
{
    private static readonly int[] ExpectedJoystickPorts = [1, 2, 3, 4];

    [Fact]
    public void ModuleMetadata_And_DiRegistrations_AreCorrect()
    {
        Atari5200Module module = new();
        Assert.Equal("atari5200", module.Presentation.Id);
        Assert.Equal("Atari 5200", module.Name);
        Assert.Equal(73, module.Presentation.Order);
        Assert.Equal("\uE7FC", module.Presentation.Glyph);
        Assert.Equal("5200", module.Presentation.BadgeCaption);
        Assert.Equal("Nav_Atari5200", module.Presentation.NavigationLabelKey);

        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        IEmulatorRuntimeController runtime = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        IEmulatorCartridgeController cartridge = scope.ServiceProvider.GetRequiredService<IEmulatorCartridgeController>();
        IEmulatorJoystickController joystick = scope.ServiceProvider.GetRequiredService<IEmulatorJoystickController>();
        Atari5200ViewModel vm = scope.ServiceProvider.GetRequiredService<Atari5200ViewModel>();

        Assert.Equal("atari5200", runtime.MachineId);
        Assert.Same(vm, runtime);
        Assert.Same(vm, cartridge);
        Assert.Same(vm, joystick);
        Assert.Equal("MOS 6502", vm.CpuArchitecture);
        Assert.Equal(".a52state", vm.StateFileExtension);
        Assert.Equal(ExpectedJoystickPorts, vm.JoystickPorts);
    }

    [Fact]
    public void ViewModel_Cartridge_Joystick_And_Keyboard_WorkCorrectly()
    {
        using Atari5200EmulatorSession session = new(new StubLocalization());
        using Atari5200ViewModel vm = new(session, new StubSettings(), new StubLocalization());

        Assert.False(vm.IsCartridgeInserted);
        Assert.False(vm.InsertCartridge("nonexistent.a52"));

        string romPath = Path.Combine(Path.GetTempPath(), $"atari5200-test-{Guid.NewGuid():N}.a52");
        try
        {
            byte[] rom = new byte[16 * 1024];
            rom[0] = 0xAA;
            rom[1] = 0x55;
            File.WriteAllBytes(romPath, rom);

            Assert.True(vm.InsertCartridge(romPath));
            Assert.True(vm.IsCartridgeInserted);
            Assert.Equal(Path.GetFileName(romPath), vm.CartridgeName);
            Assert.Equal(0xAA, session.ReadMemory(0x4000, 1)[0]);

            Assert.True(vm.SetJoystick(1, up: true, down: false, left: false, right: false, fire: true));
            Assert.True(vm.SetJoystick(4, up: false, down: true, left: false, right: false, fire: false));
            Assert.False(vm.SetJoystick(5, up: false, down: false, left: false, right: false, fire: false));

            Assert.True(vm.HandleKeyDown(Key.Up, ModifierKeys.None));
            Assert.True(vm.HandleKeyDown(Key.Space, ModifierKeys.None));
            vm.HandleKeyUp(Key.Up);
            vm.ReleaseKeys();

            Assert.True(vm.EjectCartridge());
            Assert.False(vm.IsCartridgeInserted);
        }
        finally
        {
            if (File.Exists(romPath))
            {
                File.Delete(romPath);
            }
        }
    }

    [Fact]
    public void SaveState_RoundTrips_Session_And_Rejects_Invalid_Data()
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"atari5200-state-{Guid.NewGuid():N}.a52");
        try
        {
            byte[] rom = new byte[8 * 1024];
            rom[0] = 0xAA;
            rom[1] = 0x55;
            File.WriteAllBytes(romPath, rom);

            using Atari5200EmulatorSession session = new(new StubLocalization());
            Assert.True(session.InsertCartridge(romPath));
            session.StepInstruction();

            uint expectedPc = session.ReadRegisters().Single(r => r.Name == "PC").Value;
            byte[] state = session.SaveState();

            session.Reset();
            Assert.True(session.EjectCartridge());
            Assert.False(session.IsCartridgeInserted);

            session.LoadState(state);
            Assert.True(session.IsCartridgeInserted);
            Assert.Equal(romPath, session.CartridgePath);
            Assert.Equal(expectedPc, session.ReadRegisters().Single(r => r.Name == "PC").Value);

            Assert.Throws<InvalidDataException>(() => session.LoadState([1, 2, 3]));
        }
        finally
        {
            if (File.Exists(romPath))
            {
                File.Delete(romPath);
            }
        }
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

    [Fact]
    public void HostGamepadForPort_RoutesAllFourSlotsSimultaneously()
    {
        StubSettings settings = new();
        _ = settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["atari5200"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1),
                    new GamepadPortAssignment(3, 2),
                    new GamepadPortAssignment(4, 3)
                ]
            }
        });
        FakeGamepad gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadDown, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[2] = new GamepadState(true, 2, GamepadButtons.DPadLeft, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[3] = new GamepadState(true, 3, GamepadButtons.DPadRight | GamepadButtons.B, 0, 0, 0, 0, 0, 0);

        using Atari5200EmulatorSession session = new(new StubLocalization());
        using Atari5200ViewModel vm = new(session, settings, new StubLocalization(), gamepad);
        _ = session.StepFrame();

        Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Up | WpfApp4.Emu.Abstractions.JoystickButtons.Fire, session.GetGamepadButtons(1));
        Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Down, session.GetGamepadButtons(2));
        Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Left, session.GetGamepadButtons(3));
        Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Right | WpfApp4.Emu.Abstractions.JoystickButtons.Fire, session.GetGamepadButtons(4));
    }

    private sealed class FakeGamepad : IGamepadInputService
    {
        public Dictionary<int, GamepadState> StatesBySlot { get; } = [];
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) =>
            StatesBySlot.TryGetValue(slotIndex, out GamepadState state) ? state : new(false, slotIndex, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
        public IReadOnlyList<int> GetConnectedSlots() => [.. StatesBySlot.Keys];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
    }
}
