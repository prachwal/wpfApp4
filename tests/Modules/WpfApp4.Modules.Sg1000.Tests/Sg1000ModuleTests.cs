using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Modules.Sg1000.Services;
using WpfApp4.Modules.Sg1000.ViewModels;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Sg1000.Tests;

public class Sg1000ModuleTests
{
    private static readonly int[] ExpectedJoystickPorts = [1, 2];

    [Fact]
    public void TestModuleMetadata()
    {
        Sg1000Module module = new();
        Assert.Equal("sg1000", Sg1000Module.ModuleId);
        Assert.Equal("sg1000", module.Presentation.Id);
        Assert.Equal(72, module.Order);
        Assert.Equal("SG", module.Presentation.BadgeCaption);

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
        Sg1000ViewModel vm = scope.ServiceProvider.GetRequiredService<Sg1000ViewModel>();

        Assert.Equal("sg1000", runtime.MachineId);
        Assert.Same(vm, runtime);
        Assert.Same(vm, cartridge);
        Assert.Same(vm, joystick);
        Assert.Same(vm, profileSelector);
    }

    [Fact]
    public void TestSessionProfileSwitchingAndCartridge()
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"sg1000-test-{Guid.NewGuid():N}.sg");
        try
        {
            File.WriteAllBytes(romPath, [0x3E, 0x42, 0xC9]);

            using Sg1000EmulatorSession session = new(new StubLocalization());
            Assert.Equal("sg1000", session.SelectedProfileId);

            Assert.True(session.SelectProfile("sc3000"));
            Assert.Equal("sc3000", session.SelectedProfileId);
            Assert.False(session.SelectProfile("unknown"));

            Assert.True(session.InsertCartridge(romPath));
            Assert.True(session.IsCartridgeInserted);
            session.StepInstruction();

            byte[] state = session.SaveState();
            Assert.NotEmpty(state);

            Assert.True(session.EjectCartridge());
            Assert.False(session.IsCartridgeInserted);

            session.LoadState(state);
            Assert.True(session.IsCartridgeInserted);
            Assert.Equal("sc3000", session.SelectedProfileId);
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
    public void TestViewModelWiring()
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"sg1000-vm-{Guid.NewGuid():N}.sg");
        try
        {
            File.WriteAllBytes(romPath, [0xC9]);

            using Sg1000EmulatorSession session = new(new StubLocalization());
            using Sg1000ViewModel vm = new(session, new StubSettings(), new StubLocalization());

            Assert.Equal("Zilog Z80", vm.CpuArchitecture);
            Assert.Equal(".sgstate", vm.StateFileExtension);
            Assert.Equal(ExpectedJoystickPorts, vm.JoystickPorts);

            Assert.True(vm.SelectProfile("sc3000"));
            Assert.Equal("sc3000", vm.SelectedProfileId);

            Assert.True(vm.SetJoystick(1, up: true, down: false, left: false, right: false, fire: true));
            Assert.False(vm.SetJoystick(3, up: false, down: false, left: false, right: false, fire: false));
            Assert.True(vm.HandleKeyDown(Key.Up, ModifierKeys.None));
            vm.HandleKeyUp(Key.Up);
            vm.ReleaseKeys();

            Assert.True(vm.InsertCartridge(romPath));
            Assert.True(vm.IsCartridgeInserted);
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
    public void TestHostGamepadForPortRoutesPort1AndPort2Simultaneously()
    {
        StubSettings settings = new();
        _ = settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["sg1000"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });
        FakeGamepad gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using Sg1000EmulatorSession session = new(new StubLocalization());
        using Sg1000ViewModel vm = new(session, settings, new StubLocalization(), gamepad);
        _ = session.StepFrame();

        Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Up | WpfApp4.Emu.Abstractions.JoystickButtons.Fire, session.GetGamepadButtons(1));
        Assert.Equal(WpfApp4.Emu.Abstractions.JoystickButtons.Right, session.GetGamepadButtons(2));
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
