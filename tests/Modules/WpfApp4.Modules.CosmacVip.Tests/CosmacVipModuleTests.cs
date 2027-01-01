using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.CosmacVip.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.CosmacVip.Tests;

public sealed class CosmacVipModuleTests
{
    private static readonly int[] ExpectedJoystickPorts = [1];

    [Fact]
    public void ModuleMetadata_And_DiRegistrations_AreCorrect()
    {
        CosmacVipModule module = new();
        Assert.Equal("cosmacvip", module.Presentation.Id);
        Assert.Equal("COSMAC VIP", module.Name);
        Assert.Equal(74, module.Presentation.Order);
        Assert.Equal("\uEEA1", module.Presentation.Glyph);
        Assert.Equal("VIP", module.Presentation.BadgeCaption);
        Assert.Equal("Nav_CosmacVip", module.Presentation.NavigationLabelKey);

        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        IEmulatorRuntimeController runtime = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        IEmulatorCartridgeController cartridge = scope.ServiceProvider.GetRequiredService<IEmulatorCartridgeController>();
        IEmulatorJoystickController joystick = scope.ServiceProvider.GetRequiredService<IEmulatorJoystickController>();
        CosmacVipViewModel vm = scope.ServiceProvider.GetRequiredService<CosmacVipViewModel>();

        Assert.Equal("cosmacvip", runtime.MachineId);
        Assert.Same(vm, runtime);
        Assert.Same(vm, cartridge);
        Assert.Same(vm, joystick);
        Assert.Equal("RCA CDP1802", vm.CpuArchitecture);
        Assert.Equal(".vipstate", vm.StateFileExtension);
        Assert.Equal(ExpectedJoystickPorts, vm.JoystickPorts);
    }

    [Fact]
    public void ViewModel_Cartridge_Joystick_And_Keyboard_WorkCorrectly()
    {
        using CosmacVipEmulatorSession session = new(new StubLocalization());
        using CosmacVipViewModel vm = new(session, new StubSettings(), new StubLocalization());

        Assert.False(vm.IsCartridgeInserted);
        Assert.False(vm.InsertCartridge("nonexistent.ch8"));

        string romPath = Path.Combine(Path.GetTempPath(), $"cosmacvip-test-{Guid.NewGuid():N}.ch8");
        try
        {
            byte[] rom = [0xF8, 0x42, 0xA1, 0x30, 0x03];
            File.WriteAllBytes(romPath, rom);

            Assert.True(vm.InsertCartridge(romPath));
            Assert.True(vm.IsCartridgeInserted);
            Assert.Equal(Path.GetFileName(romPath), vm.CartridgeName);
            Assert.Equal(0xF8, session.ReadMemory(0x0200, 1)[0]);

            Assert.True(vm.SetJoystick(1, up: true, down: false, left: false, right: false, fire: false));
            Assert.False(vm.SetJoystick(2, up: false, down: false, left: false, right: false, fire: false));

            Assert.True(vm.HandleKeyDown(Key.D5, ModifierKeys.None));
            vm.HandleKeyUp(Key.D5);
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
        string romPath = Path.Combine(Path.GetTempPath(), $"cosmacvip-state-{Guid.NewGuid():N}.ch8");
        try
        {
            byte[] rom = [0xF8, 0x42, 0xA1, 0x30, 0x03];
            File.WriteAllBytes(romPath, rom);

            using CosmacVipEmulatorSession session = new(new StubLocalization());
            Assert.True(session.InsertCartridge(romPath));
            session.StepInstruction();

            uint expectedR0 = session.ReadRegisters().Single(r => r.Name == "R0").Value;
            byte[] state = session.SaveState();

            session.Reset();
            Assert.True(session.EjectCartridge());
            Assert.False(session.IsCartridgeInserted);

            session.LoadState(state);
            Assert.True(session.IsCartridgeInserted);
            Assert.Equal(romPath, session.CartridgePath);
            Assert.Equal(expectedR0, session.ReadRegisters().Single(r => r.Name == "R0").Value);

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

    [Fact]
    public void GamepadAssignmentDrivesKeypadAndPreservesRemoteInput()
    {
        StubSettings settings = new();
        settings.Current.ControllerPortAssignments[CosmacVipModule.ModuleId] =
        [
            new GamepadPortAssignment(1, 1)
        ];
        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using CosmacVipEmulatorSession session = new(new StubLocalization());
        using CosmacVipViewModel vm = new(session, settings, new StubLocalization(), gamepadInputService: gamepad);

        _ = session.StepFrame();
        Assert.Equal((byte)0x06, session.ActiveKeypadKey);

        Assert.True(vm.SetJoystick(1, up: true, down: false, left: false, right: false, fire: false));
        _ = session.StepFrame();
        Assert.Equal((byte)0x02, session.ActiveKeypadKey);

        Assert.True(vm.SetJoystick(1, up: false, down: false, left: false, right: false, fire: false));
        _ = session.StepFrame();
        Assert.Equal((byte)0x06, session.ActiveKeypadKey);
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
