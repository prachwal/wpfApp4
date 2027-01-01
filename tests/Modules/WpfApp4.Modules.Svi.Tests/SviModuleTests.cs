using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Modules.Svi.Services;
using WpfApp4.Modules.Svi.ViewModels;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Svi.Tests;

public sealed class SviModuleTests
{
    private static readonly int[] ExpectedJoystickPorts = [1, 2];

    [Fact]
    public void ModuleMetadataAndDiRegistrationsAreCorrect()
    {
        SviModule module = new();
        Assert.Equal("svi", module.Presentation.Id);
        Assert.Equal("Spectravideo SVI", module.Name);
        Assert.Equal(76, module.Presentation.Order);
        Assert.Equal("\uE7FC", module.Presentation.Glyph);
        Assert.Equal("SVI", module.Presentation.BadgeCaption);
        Assert.Equal("Nav_Svi", module.Presentation.NavigationLabelKey);

        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        module.RegisterServices(services, new ConfigurationBuilder().Build());

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        IEmulatorRuntimeController runtime = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        IEmulatorCartridgeController cartridge = scope.ServiceProvider.GetRequiredService<IEmulatorCartridgeController>();
        IEmulatorJoystickController joystick = scope.ServiceProvider.GetRequiredService<IEmulatorJoystickController>();
        SviViewModel vm = scope.ServiceProvider.GetRequiredService<SviViewModel>();

        Assert.Equal("svi", runtime.MachineId);
        Assert.Same(vm, runtime);
        Assert.Same(vm, cartridge);
        Assert.Same(vm, joystick);
        Assert.Equal("Zilog Z80", vm.CpuArchitecture);
        Assert.Equal(".svistate", vm.StateFileExtension);
        Assert.Equal(ExpectedJoystickPorts, vm.JoystickPorts);
    }

    [Fact]
    public void ViewModelCartridgeAndJoystickWorkCorrectly()
    {
        using SviEmulatorSession session = new(new StubLocalization());
        using SviViewModel vm = new(session, new StubSettings(), new StubLocalization());

        Assert.False(vm.IsCartridgeInserted);
        Assert.False(vm.InsertCartridge("nonexistent.rom"));

        Assert.IsAssignableFrom<IMatrixKeyboard>(session);
        Assert.True(vm.HandleKeyDown(Key.A, ModifierKeys.None));
        Assert.False(vm.HandleKeyDown(Key.F12, ModifierKeys.None));
        vm.HandleKeyUp(Key.A);
        vm.ReleaseKeys();
    }

    [Fact]
    public void MultiGamepadPortsRouteSimultaneouslyAndPreserveRemoteInput()
    {
        StubSettings settings = new();
        settings.Current.ControllerPortAssignments[SviModule.ModuleId] =
        [
            new GamepadPortAssignment(1, 0),
            new GamepadPortAssignment(2, 1)
        ];
        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using SviEmulatorSession session = new(new StubLocalization());
        using SviViewModel vm = new(session, settings, new StubLocalization(), gamepadInputService: gamepad);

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
