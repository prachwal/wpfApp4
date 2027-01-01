using System.ComponentModel;
using System.Globalization;
using System.IO;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.SinclairQl.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.SinclairQl.Tests;

public sealed class SinclairQlViewModelTests
{
    [Fact]
    public void RuntimeViewModelExposes68008MemoryDebugger()
    {
        using SinclairQlEmulatorSession session = new(_ => null);
        using SinclairQlViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
        IEmulatorDebuggerController debugger = Assert.IsAssignableFrom<IEmulatorDebuggerController>(viewModel);

        Assert.Equal("Motorola 68008-compatible (68000 core)", debugger.CpuArchitecture);
        Assert.Equal(0x000F_FFFFu, debugger.MaximumDebugAddress);
        Assert.NotEmpty(debugger.ReadRegisters());
        Assert.Equal(16, debugger.ReadMemory(0, 16).Length);
        Assert.NotEmpty(debugger.DisassembleAt(0, 1));
        Assert.True(debugger.ToggleBreakpoint(0x1000));
        Assert.Contains(0x1000u, debugger.GetBreakpoints());
    }

    [Fact]
    public void DisplayOptionsExposeSharedScanlinesAndAspectScaling()
    {
        using SinclairQlEmulatorSession session = new(_ => null);
        using SinclairQlViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
        IEmulatorDisplayOptions display = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(viewModel);

        display.ShowScanlines = true;
        display.ScalingMode = MonitorScalingMode.Fit;

        Assert.True(display.ShowScanlines);
        Assert.Equal(MonitorScalingMode.Fit, display.ScalingMode);
    }

    [Fact]
    public void FirmwareStatusRefreshesWhenTheSelectedProfileChanges()
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"ql-vm-rom-{Guid.NewGuid():N}.rom");
        File.WriteAllBytes(romPath, new byte[48 * 1024]);
        try
        {
            using SinclairQlEmulatorSession session = new(name => name == "ql_js.rom" ? romPath : null);
            using SinclairQlViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
            List<string?> changedProperties = [];
            viewModel.PropertyChanged += (_, e) => changedProperties.Add(e.PropertyName);

            Assert.Equal("SinclairQl_RomReady", viewModel.FirmwareStatus);
            Assert.True(viewModel.SelectProfile("ql-mg"));

            Assert.Equal("SinclairQl_RomMissing", viewModel.FirmwareStatus);
            Assert.Contains(nameof(SinclairQlViewModel.FirmwareStatus), changedProperties);
        }
        finally
        {
            File.Delete(romPath);
        }
    }

    [Fact]
    public void RuntimeViewModelExposesMicrodriveControllerAndForwardsOperations()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ql-vm-{Guid.NewGuid():N}.mdv");
        using SinclairQlEmulatorSession session = new(_ => null);
        using SinclairQlViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
        Assert.IsAssignableFrom<IEmulatorMicrodriveController>(viewModel);
        IEmulatorSerialHost serialHost = Assert.IsAssignableFrom<IEmulatorSerialHost>(viewModel);
        Assert.Same(viewModel.Serial, serialHost.SerialController);
        Assert.True(viewModel.Serial.IsSerialAvailable);

        try
        {
            Assert.Equal(2, viewModel.Microdrives.Count);
            Assert.True(viewModel.CreateMicrodriveCartridge(0, path));
            Assert.Equal(Path.GetFileName(path), viewModel.Microdrives[0].CartridgeName);
            Assert.True(viewModel.SetMicrodriveWriteProtection(0, true));
            Assert.True(viewModel.Microdrives[0].IsWriteProtected);
            Assert.True(viewModel.SetMicrodriveWriteProtection(0, false));
            Assert.True(viewModel.SaveMicrodriveCartridge(0));
            Assert.True(viewModel.EjectMicrodriveCartridge(0));
            Assert.Null(viewModel.Microdrives[0].CartridgeName);
            Assert.False(viewModel.InsertMicrodriveCartridge(3, path));
            Assert.NotNull(viewModel.MicrodriveError);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void MicrodriveErrorLocalizesMediaInUseException()
    {
        string path = Path.Combine(Path.GetTempPath(), $"ql-vm-inuse-{Guid.NewGuid():N}.mdv");
        File.WriteAllBytes(path, new byte[WpfApp4.Emu.Machines.SinclairQl.QlMicrodriveImage.StreamLength]);
        try
        {
            using SinclairQlEmulatorSession holder = new(_ => null);
            using SinclairQlEmulatorSession session = new(_ => null);
            using SinclairQlViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
            Assert.True(holder.InsertMicrodriveCartridge(0, path));
            Assert.False(viewModel.InsertMicrodriveCartridge(0, path));
            Assert.Equal(MediaInUseException.MessageKey, session.MicrodriveError);
            Assert.Equal($"{MediaInUseException.MessageKey}:{Path.GetFileName(path)}", viewModel.MicrodriveError);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void MultiGamepadPortsRouteSimultaneouslyAndPreserveRemoteInput()
    {
        StubSettings settings = new();
        settings.Current.ControllerPortAssignments[SinclairQlModule.ModuleId] =
        [
            new GamepadPortAssignment(1, 0),
            new GamepadPortAssignment(2, 1)
        ];
        FakeGamepadInputService gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        using SinclairQlEmulatorSession session = new(_ => null);
        using SinclairQlViewModel viewModel = new(session, settings, new StubLocalization(), gamepadInputService: gamepad);

        Assert.True(viewModel.SetJoystick(2, up: false, down: true, left: false, right: false, fire: false));
        _ = session.StepFrame();

        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystickButtons(1));
        Assert.Equal(JoystickButtons.Right | JoystickButtons.Down, session.GetJoystickButtons(2));
        Assert.Equal(0x44, session.GetMatrixRow(1) & 0x44);
        Assert.Equal(0x18, session.GetMatrixRow(0) & 0x18);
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
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(',', args)}";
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
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }
}
