using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Modules.MasterSystem.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.MasterSystem.Tests;

public sealed class MasterSystemModuleTests
{
    private static readonly int[] ExpectedJoystickPorts = [1, 2];

    [Fact]
    public void ModuleMetadata_And_DiRegistrations_AreCorrect()
    {
        MasterSystemModule module = new();
        Assert.Equal("mastersystem", MasterSystemModule.ModuleId);
        Assert.Equal("mastersystem", module.Presentation.Id);
        Assert.Equal("Sega Master System / Game Gear", module.Name);
        Assert.Equal(75, module.Presentation.Order);
        Assert.Equal("\uE7FC", module.Presentation.Glyph);
        Assert.Equal("SMS", module.Presentation.BadgeCaption);
        Assert.Equal("Nav_MasterSystem", module.Presentation.NavigationLabelKey);

        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        IEmulatorRuntimeController runtime = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        IEmulatorCartridgeController cartridge = scope.ServiceProvider.GetRequiredService<IEmulatorCartridgeController>();
        IEmulatorJoystickController joystick = scope.ServiceProvider.GetRequiredService<IEmulatorJoystickController>();
        IEmulatorProfileSelector profileSelector = scope.ServiceProvider.GetRequiredService<IEmulatorProfileSelector>();
        MasterSystemViewModel vm = scope.ServiceProvider.GetRequiredService<MasterSystemViewModel>();

        Assert.Equal("mastersystem", runtime.MachineId);
        Assert.Same(vm, runtime);
        Assert.Same(vm, cartridge);
        Assert.Same(vm, joystick);
        Assert.Same(vm, profileSelector);
        Assert.Equal("Zilog Z80", vm.CpuArchitecture);
        Assert.Equal(".smsstate", vm.StateFileExtension);
        Assert.Equal(ExpectedJoystickPorts, vm.JoystickPorts);
    }

    [Fact]
    public void ViewModel_ProfileSwitching_Cartridge_Joystick_And_Keyboard_WorkCorrectly()
    {
        using SmsEmulatorSession session = new(new StubLocalization());
        using MasterSystemViewModel vm = new(session, new StubSettings(), new StubLocalization());

        Assert.Equal("sms", session.SelectedProfileId);
        Assert.Equal(256, session.FrameWidth);
        Assert.Equal(192, session.FrameHeight);

        Assert.True(vm.SelectProfile("gg"));
        Assert.Equal("gg", vm.SelectedProfileId);
        Assert.Equal("gg", session.SelectedProfileId);
        Assert.Equal(160, session.FrameWidth);
        Assert.Equal(144, session.FrameHeight);

        Assert.False(vm.SelectProfile("unknown"));
        Assert.True(vm.SelectProfile("sms"));
        Assert.Equal(256, session.FrameWidth);
        Assert.Equal(192, session.FrameHeight);

        Assert.False(vm.IsCartridgeInserted);
        Assert.False(vm.InsertCartridge("nonexistent.sms"));

        string smsPath = Path.Combine(Path.GetTempPath(), $"sms-test-{Guid.NewGuid():N}.sms");
        string ggPath = Path.Combine(Path.GetTempPath(), $"gg-test-{Guid.NewGuid():N}.gg");
        try
        {
            byte[] rom = new byte[16 * 1024];
            rom[0] = 0xF3;
            rom[1] = 0xC3;
            File.WriteAllBytes(smsPath, rom);
            File.WriteAllBytes(ggPath, rom);

            Assert.True(vm.InsertCartridge(smsPath));
            Assert.True(vm.IsCartridgeInserted);
            Assert.Equal(Path.GetFileName(smsPath), vm.CartridgeName);
            Assert.Equal(0xF3, session.ReadMemory(0x0000, 1)[0]);

            Assert.True(vm.InsertCartridge(ggPath));
            Assert.True(vm.IsCartridgeInserted);
            Assert.Equal(Path.GetFileName(ggPath), vm.CartridgeName);

            Assert.True(vm.SetJoystick(1, up: true, down: false, left: false, right: false, fire: true));
            Assert.True(vm.SetJoystick(2, up: false, down: true, left: false, right: false, fire: false));
            Assert.False(vm.SetJoystick(3, up: false, down: false, left: false, right: false, fire: false));

            Assert.True(vm.HandleKeyDown(Key.Up, ModifierKeys.None));
            Assert.True(vm.HandleKeyDown(Key.X, ModifierKeys.None));
            Assert.True(vm.HandleKeyDown(Key.Enter, ModifierKeys.None));
            vm.HandleKeyUp(Key.Up);
            vm.ReleaseKeys();

            Assert.True(vm.EjectCartridge());
            Assert.False(vm.IsCartridgeInserted);
        }
        finally
        {
            if (File.Exists(smsPath))
            {
                File.Delete(smsPath);
            }

            if (File.Exists(ggPath))
            {
                File.Delete(ggPath);
            }
        }
    }

    [Fact]
    public void SaveState_RoundTrips_Session_And_Rejects_Invalid_Data()
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"sms-state-{Guid.NewGuid():N}.gg");
        try
        {
            byte[] rom = new byte[16 * 1024];
            rom[0] = 0x3E; // LD A, $42
            rom[1] = 0x42;
            rom[2] = 0x00; // NOP
            File.WriteAllBytes(romPath, rom);

            using SmsEmulatorSession session = new(new StubLocalization());
            Assert.True(session.SelectProfile("gg"));
            Assert.True(session.InsertCartridge(romPath));
            session.StepInstruction();

            uint expectedPc = session.ReadRegisters().Single(r => r.Name == "PC").Value;
            byte[] state = session.SaveState();

            Assert.True(session.SelectProfile("sms"));
            Assert.True(session.EjectCartridge());
            Assert.False(session.IsCartridgeInserted);

            session.LoadState(state);
            Assert.Equal("gg", session.SelectedProfileId);
            Assert.Equal(160, session.FrameWidth);
            Assert.Equal(144, session.FrameHeight);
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
    public void HostGamepadForPort_RoutesPort1AndPort2Simultaneously()
    {
        StubSettings settings = new();
        _ = settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["mastersystem"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });
        FakeGamepad gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadLeft, 0, 0, 0, 0, 0, 0);

        using SmsEmulatorSession session = new(new StubLocalization());
        using MasterSystemViewModel vm = new(session, settings, new StubLocalization(), gamepad);
        _ = session.StepFrame();

        Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Up | WpfApp4.Emu.Abstractions.JoystickButtons.Fire, session.GetGamepadButtons(1));
        Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Left, session.GetGamepadButtons(2));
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
