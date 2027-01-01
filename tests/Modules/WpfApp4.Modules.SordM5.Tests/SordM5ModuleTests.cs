using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Modules.SordM5.Services;
using WpfApp4.Modules.SordM5.ViewModels;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.SordM5.Tests;

public sealed class SordM5ModuleTests
{
    private static readonly int[] ExpectedJoystickPorts = [1, 2];
    private static readonly string[] ExpectedProfileIds = ["sordm5", "sordm5-32k"];

    [Fact]
    public void ModuleMetadataAndDiRegistrationsAreCorrect()
    {
        SordM5Module module = new();
        Assert.Equal("sordm5", module.Presentation.Id);
        Assert.Equal("Sord M5", module.Name);
        Assert.Equal(79, module.Presentation.Order);
        Assert.Equal("\uE7FC", module.Presentation.Glyph);
        Assert.Equal("M5", module.Presentation.BadgeCaption);
        Assert.Equal("Nav_SordM5", module.Presentation.NavigationLabelKey);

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
        SordM5ViewModel vm = scope.ServiceProvider.GetRequiredService<SordM5ViewModel>();

        Assert.Equal("sordm5", runtime.MachineId);
        Assert.Same(vm, runtime);
        Assert.Same(vm, cartridge);
        Assert.Same(vm, joystick);
        Assert.Same(vm, profileSelector);
        Assert.Equal("Zilog Z80", vm.CpuArchitecture);
        Assert.Equal(".m5state", vm.StateFileExtension);
        Assert.Equal(ExpectedJoystickPorts, vm.JoystickPorts);
        Assert.Equal(ExpectedProfileIds, profileSelector.AvailableProfileIds);
        Assert.Equal("sordm5", profileSelector.SelectedProfileId);
    }

    [Fact]
    public void ViewModelCartridgeAndJoystickWorkCorrectly()
    {
        using SordM5EmulatorSession session = new(new StubLocalization());
        Assert.IsAssignableFrom<IRasterMachineSession>(session);
        Assert.IsAssignableFrom<IMachineDebugSession>(session);
        Assert.IsAssignableFrom<IWavRecordingSession>(session);
        Assert.IsAssignableFrom<IEmulatorProfileSelector>(session);
        Assert.Equal(ExpectedProfileIds, session.AvailableProfileIds);

        using SordM5ViewModel vm = new(session, new StubSettings(), new StubLocalization());

        Assert.False(vm.IsCartridgeInserted);
        Assert.Equal("SordM5_NoCartridge", vm.CartridgeName);
        Assert.Null(vm.MediaError);
        Assert.NotNull(vm.BrowseCartridgeCommand);
        Assert.NotNull(vm.EjectCartridgeCommand);

        List<string?> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.False(vm.InsertCartridge("nonexistent.rom"));
        Assert.Contains(nameof(SordM5ViewModel.IsCartridgeInserted), changed);
        Assert.Contains(nameof(SordM5ViewModel.CartridgeName), changed);
        Assert.Contains(nameof(SordM5ViewModel.MediaError), changed);

        Assert.True(vm.SetJoystick(1, true, false, false, true, true));
        Assert.False(vm.SetJoystick(3, false, false, false, false, false));

        Assert.True(vm.SelectProfile("sordm5-32k"));
        Assert.Equal("sordm5-32k", vm.SelectedProfileId);
        Assert.False(vm.SelectProfile("unknown-profile"));
        Assert.Equal("sordm5-32k", vm.SelectedProfileId);

        Assert.True(vm.PowerOn());
        vm.StepSingleFrame();
        uint[] frame = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;
        Assert.True(session.TryRender(ref version, frame));
        Assert.False(session.TryRender(ref version, frame));

        CpuRegisterSnapshot pc = Assert.Single(session.ReadRegisters(), r => r.Name == "PC");
        Assert.Equal(16, pc.BitWidth);
        Assert.False(string.IsNullOrWhiteSpace(session.DisassembleAt(0, 1)));

        Assert.IsAssignableFrom<IMatrixKeyboard>(session);
        Assert.True(vm.HandleKeyDown(Key.A, ModifierKeys.None));
        Assert.False(vm.HandleKeyDown(Key.F12, ModifierKeys.None));
        vm.HandleKeyUp(Key.A);
        vm.ReleaseKeys();
    }

    [Fact]
    public void AttachedPrinterSignalsReadyAfterResetAndRestore()
    {
        using SordM5EmulatorSession session = new(new StubLocalization());
        byte[] disconnectedState = session.SaveState();
        Assert.False(ReadPrinterLine(disconnectedState));

        Assert.True(session.SetPrinter("fx80"));
        Assert.True(ReadPrinterLine(session.SaveState()));
        session.Reset();
        Assert.True(ReadPrinterLine(session.SaveState()));
        session.LoadState(disconnectedState);
        byte[] connectedState = session.SaveState();
        Assert.True(ReadPrinterLine(connectedState));

        Assert.True(session.SetPrinter(null));
        session.LoadState(connectedState);
        Assert.False(ReadPrinterLine(session.SaveState()));
    }

    private static bool ReadPrinterLine(byte[] snapshot)
    {
        using JsonDocument document = JsonDocument.Parse(snapshot);
        return document.RootElement.GetProperty("Machine").GetProperty("Bus").GetProperty("PrinterBusy").GetBoolean();
    }

    [Fact]
    public void MultiGamepadPortsRouteSimultaneouslyAndPreserveRemoteInput()
    {
        StubSettings settings = new();
        settings.Current.ControllerPortAssignments[SordM5Module.ModuleId] =
        [
            new GamepadPortAssignment(1, 0),
            new GamepadPortAssignment(2, 1)
        ];
        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using SordM5EmulatorSession session = new(new StubLocalization());
        using SordM5ViewModel vm = new(session, settings, new StubLocalization(), gamepadInputService: gamepad);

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
