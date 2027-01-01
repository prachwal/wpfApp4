using System.ComponentModel;
using System.Globalization;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Machines.X68000;
using WpfApp4.Modules.X68000;
using WpfApp4.Modules.X68000.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.X68000.Tests;

public sealed class X68000ModuleTests
{
    [Fact]
    public void RawFloppyMountsThroughControllerAndSurvivesRebuild()
    {
        string path = WriteFixture(new byte[77 * 2 * 8 * 1024]);
        try
        {
            using X68000EmulatorSession session = new(new StubLocalization(), _ => null);
            Assert.True(session.InsertDisk(path, 1));
            Assert.Equal(path, session.DiskDrives[1].Path);
            session.PowerCycle();
            Assert.Equal(path, session.DiskDrives[1].Path);
            Assert.True(session.SaveDisk(1));
            Assert.True(session.EjectDisk(1));
            Assert.Null(session.DiskDrives[1].Path);
        }
        finally { File.Delete(path); }
    }
    [Fact]
    public void MissingIplDisablesCpuAndScopedControllerSharesViewModel()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        new X68000Module().RegisterServices(services, new ConfigurationBuilder().Build());
        services.AddScoped(provider => new X68000EmulatorSession(
            provider.GetRequiredService<ILocalizationService>(), _ => null));
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        X68000ViewModel viewModel = scope.ServiceProvider.GetRequiredService<X68000ViewModel>();
        X68000EmulatorSession session = scope.ServiceProvider.GetRequiredService<X68000EmulatorSession>();
        IEmulatorRuntimeController controller = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        IEmulatorJoystickController joysticks = scope.ServiceProvider.GetRequiredService<IEmulatorJoystickController>();

        Assert.Same(viewModel, controller);
        Assert.Same(viewModel, joysticks);
        Assert.Equal([1, 2], joysticks.JoystickPorts);
        Assert.True(joysticks.SetJoystick(2, true, false, false, true, true));
        Assert.False(joysticks.SetJoystick(3, false, false, false, false, false));
        Assert.Equal((byte)0xD6, session.Machine.Bus.Capture().Joysticks![1]);
        Assert.Equal("x68000", controller.MachineId);
        Assert.False(session.HasIplRom);
        Assert.False(session.HasCgRom);
        Assert.False(session.StepFrame());
        session.StepInstruction();
        Assert.True(session.TypeText("A1\n"));
        Assert.False(session.TypeText("A€"));
        Assert.Equal(0, session.TotalCycles);
        Assert.Equal(["x68000-cz600c-10mhz-1m"], session.Profiles.Select(profile => profile.Id));
        byte[] save = session.SaveState();
        session.Reset(); session.LoadState(save);
        Assert.Equal("x68000-cz600c-10mhz-1m", session.SelectedProfileId);
    }

    [Fact]
    public void HostGamepadMapsConfiguredBindingsToJoystickAndClearsOnDisconnect()
    {
        StubLocalization localization = new();
        StubSettings settings = new();
        settings.Current.ControllerTargetMappings["joystick-1btn"] = new(StringComparer.Ordinal)
        {
            ["Up"] = "B",
            ["Right"] = "DPadRight",
            ["Fire"] = "X"
        };
        StubGamepad gamepad = new(new GamepadState(true, 0,
            GamepadButtons.B | GamepadButtons.DPadRight | GamepadButtons.X,
            0, 0, 0, 0, 0, 0));
        string iplPath = WriteFixture(new byte[128 * 1024]);
        try
        {
            using X68000EmulatorSession session = new(localization, file => file == "iplrom.dat" ? iplPath : null);
            using X68000ViewModel viewModel = new(session, settings, localization, gamepadInputService: gamepad);

            _ = session.StepFrame();
            Assert.True(session.TotalCycles > 0);
            Assert.Equal((byte)0xD6, session.Machine.Bus.Capture().Joysticks![0]);

            gamepad.State = new GamepadState(false, 0, GamepadButtons.None, 0, 0, 0, 0, 0, 0);
            _ = session.StepFrame();
            Assert.Equal((byte)0xFF, session.Machine.Bus.Capture().Joysticks![0]);
        }
        finally { File.Delete(iplPath); }
    }

    [Fact]
    public void HostGamepadForPortMapsMultipleSlotsToPort1AndPort2Simultaneously()
    {
        StubLocalization localization = new();
        StubSettings settings = new();
        _ = settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["x68000"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });
        StubGamepad gamepad = new(new GamepadState(false, 0, GamepadButtons.None, 0, 0, 0, 0, 0, 0));
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

        string iplPath = WriteFixture(new byte[128 * 1024]);
        try
        {
            using X68000EmulatorSession session = new(localization, file => file == "iplrom.dat" ? iplPath : null);
            using X68000ViewModel viewModel = new(session, settings, localization, gamepadInputService: gamepad);

            _ = session.StepFrame();
            byte[] joysticks = session.Machine.Bus.Capture().Joysticks!;
            // Active-low bits: Up=bit0(0x01), Down=bit1(0x02), Left=bit2(0x04), Right=bit3(0x08), Fire=bit5(0x20)
            Assert.Equal((byte)0xDE, joysticks[0]); // Up | Fire (~0x21 = 0xDE)
            Assert.Equal((byte)0xF7, joysticks[1]); // Right (~0x08 = 0xF7)
        }
        finally { File.Delete(iplPath); }
    }

    [Fact]
    public void RuntimeControlsStartPauseResumeAndPowerOff()
    {
        string iplPath = WriteFixture(new byte[128 * 1024]);
        try
        {
            StubLocalization localization = new();
            using X68000EmulatorSession session = new(localization, file => file == "iplrom.dat" ? iplPath : null);
            using X68000ViewModel viewModel = new(session, new StubSettings(), localization);

            Assert.True(viewModel.Start());
            Assert.True(viewModel.IsRunning);
            Assert.Equal("X68000_InputLabel", viewModel.InputLabel);
            viewModel.CommandInputText = "A1";
            viewModel.SendCommandTextCommand.Execute(null);
            Assert.Empty(viewModel.CommandInputText);
            Assert.Equal([0x70, 0x1E, 0x9E, 0xF0, 0x02, 0x82, 0x1D, 0x9D], session.Machine.Bus.Capture().KeyboardBytes);
            Assert.False(viewModel.SendText("€"));
            viewModel.StepSingleFrame();
            Assert.True(session.TotalCycles > 0);

            Assert.True(viewModel.Stop());
            Assert.False(viewModel.IsRunning);
            Assert.True(viewModel.IsPoweredOn);

            Assert.True(viewModel.Start());
            Assert.True(viewModel.IsRunning);
            Assert.True(viewModel.PowerOff());
            Assert.False(viewModel.IsRunning);
            Assert.False(viewModel.IsPoweredOn);
            Assert.True(viewModel.PowerOn());
            Assert.True(viewModel.IsRunning);
        }
        finally { File.Delete(iplPath); }
    }

    [Fact]
    public void SelectingLocalRomFilesValidatesSizeRebuildsMachineAndPersistsAcrossPowerCycle()
    {
        byte[] ipl = new byte[X68000Profile.IplRomBytes];
        byte[] cg = new byte[X68000Profile.CgRomBytes];
        ipl[0] = 0x12;
        cg[0] = 0x34;
        string iplPath = WriteFixture(ipl);
        string cgPath = WriteFixture(cg);
        string invalidPath = WriteFixture([0xFF]);
        try
        {
            using X68000EmulatorSession session = new(new StubLocalization(), _ => null);
            Assert.False(session.HasIplRom);
            Assert.False(session.HasCgRom);
            Assert.False(session.SelectIplRom(invalidPath));
            Assert.False(session.HasIplRom);

            Assert.True(session.SelectIplRom(iplPath));
            Assert.True(session.SelectCgRom(cgPath));
            Assert.Equal(Path.GetFullPath(iplPath), session.IplRomPath);
            Assert.Equal(Path.GetFullPath(cgPath), session.CgRomPath);
            Assert.Equal((byte)0x12, session.Machine.Bus.ReadByte(X68000Bus.IplBase, M68kFunctionCode.SupervisorData));
            Assert.Equal((byte)0x34, session.Machine.Bus.ReadByte(X68000Bus.CgRomBase, M68kFunctionCode.SupervisorData));

            session.PowerCycle();
            Assert.True(session.HasIplRom);
            Assert.True(session.HasCgRom);
            Assert.Equal((byte)0x12, session.Machine.Bus.ReadByte(X68000Bus.IplBase, M68kFunctionCode.SupervisorData));
            Assert.Equal((byte)0x34, session.Machine.Bus.ReadByte(X68000Bus.CgRomBase, M68kFunctionCode.SupervisorData));
        }
        finally { File.Delete(iplPath); File.Delete(cgPath); File.Delete(invalidPath); }
    }

    [Fact]
    public void SaveStateRejectsChangedLocalFirmware()
    {
        string iplPath = WriteFixture(new byte[128 * 1024]);
        string cgPath = WriteFixture(new byte[768 * 1024]);
        try
        {
            X68000EmulatorSession session = new(new StubLocalization(), file => file == "iplrom.dat" ? iplPath : cgPath);
            byte[] save = session.SaveState();
            byte[] changedIpl = new byte[128 * 1024]; changedIpl[0x10000] = 0xA5;
            File.WriteAllBytes(iplPath, changedIpl);

            Assert.Throws<InvalidDataException>(() => session.LoadState(save));
        }
        finally { File.Delete(iplPath); File.Delete(cgPath); }
    }

    [Fact]
    public void Low16BitDebuggerReadsResetAliasWithoutTouchingHighIplAlias()
    {
        byte[] ipl = new byte[128 * 1024];
        ipl[0x10000] = 0x12;
        ipl[0x1FFFF] = 0x7E;
        string iplPath = WriteFixture(ipl);
        string cgPath = WriteFixture(new byte[768 * 1024]);
        try
        {
            X68000EmulatorSession session = new(new StubLocalization(), file => file == "iplrom.dat" ? iplPath : cgPath);
            using X68000ViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
            IEmulatorDebuggerController debugger = Assert.IsAssignableFrom<IEmulatorDebuggerController>(viewModel);
            byte[] result = session.ReadMemory(0xFFFF, 1);

            Assert.True(viewModel.HasDebugger);
            Assert.Equal(0xFF_FFFFu, debugger.MaximumDebugAddress);
            Assert.NotEmpty(debugger.ReadRegisters());
            Assert.NotEmpty(debugger.DisassembleAt(0, 1));
            Assert.True(debugger.ToggleBreakpoint(0x1000));
            Assert.Contains(0x1000u, debugger.GetBreakpoints());
            Assert.Equal(0x7E, result[0]);
            Assert.True(session.HasIplRom);
            Assert.Equal(0x12, session.ReadMemory(0, 1)[0]);
            Assert.Equal(24, session.ReadRegisters().First(register => register.Name == "PC").BitWidth);
        }
        finally { File.Delete(iplPath); File.Delete(cgPath); }
    }

    [Fact]
    public void CaptureControllerRecordsOpmPcmAsWav()
    {
        string path = Path.Combine(Path.GetTempPath(), $"x68000-{Guid.NewGuid():N}.wav");
        StubLocalization localization = new();
        using X68000EmulatorSession session = new(localization, _ => null);
        using X68000ViewModel viewModel = new(session, new StubSettings(), localization);
        IEmulatorCaptureController capture = Assert.IsAssignableFrom<IEmulatorCaptureController>(viewModel);
        X68000Bus bus = session.Machine.Bus;
        bus.WriteByte(0xE90001, 0x28, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xE90003, 0x49, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xE90001, 0x20, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xE90003, 0xC7, M68kFunctionCode.SupervisorData);
        for (byte op = 0; op < 4; op++)
        {
            bus.WriteByte(0xE90001, (byte)(0x80 + op * 8), M68kFunctionCode.SupervisorData);
            bus.WriteByte(0xE90003, 0x1F, M68kFunctionCode.SupervisorData);
        }
        bus.WriteByte(0xE90001, 0x08, M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xE90003, 0x78, M68kFunctionCode.SupervisorData);
        bus.Advance(10_000_000);

        try
        {
            Assert.True(capture.StartWavRecording(path));
            short[] samples = new short[32];
            Assert.Equal(samples.Length / 2, session.ReadStereoSamples(samples));
            Assert.Contains(samples, sample => sample != 0);
            Assert.True(capture.IsRecordingWav);
            Assert.Equal(path, capture.StopWavRecording());
            Assert.False(capture.IsRecordingWav);

            byte[] wave = File.ReadAllBytes(path);
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wave, 0, 4));
            Assert.Equal((short)2, BitConverter.ToInt16(wave, 22));
            Assert.Equal(36 + samples.Length * sizeof(short), BitConverter.ToInt32(wave, 4));
            Assert.Equal(samples.Length * sizeof(short), BitConverter.ToInt32(wave, 40));
            Assert.Equal(samples[0], BitConverter.ToInt16(wave, 44));
        }
        finally { capture.StopWavRecording(); File.Delete(path); }
    }

    [Fact]
    public void DisplayOptionsUseSharedScanlinesAndFourByThreeViewport()
    {
        string iplPath = WriteFixture(new byte[128 * 1024]);
        try
        {
            StubLocalization localization = new();
            using X68000EmulatorSession session = new(localization, file => file == "iplrom.dat" ? iplPath : null);
            using X68000ViewModel viewModel = new(session, new StubSettings(), localization);
            IEmulatorDisplayOptions display = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(viewModel);

            Assert.True(viewModel.PowerOn());
            display.ShowScanlines = true;
            display.ScalingMode = MonitorScalingMode.Fit;
            display.CrtStrength = 50;
            display.ColorBleed = 25;
            display.Saturation = 90;
            display.CrtCurvature = 20;
            display.CrtGlow = 15;

            WriteableBitmap image = Assert.IsType<WriteableBitmap>(viewModel.ScreenImage);
            Assert.Equal((1024, 1024), (image.PixelWidth, image.PixelHeight));
            Assert.Equal(128.0, image.DpiY, precision: 3);
            Assert.True(display.ShowScanlines);
            Assert.Equal(MonitorScalingMode.Fit, display.ScalingMode);
            Assert.Equal((50, 25, 90, 20, 15), (display.CrtStrength, display.ColorBleed, display.Saturation, display.CrtCurvature, display.CrtGlow));
        }
        finally { File.Delete(iplPath); }
    }

    [Fact]
    public void SerialPanelUsesSccChannelAWithoutRequiringRom()
    {
        StubSerialFactory factory = new();
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        services.AddSingleton<ISerialPeripheralFactory>(factory);
        new X68000Module().RegisterServices(services, new ConfigurationBuilder().Build());
        services.AddScoped(provider => new X68000EmulatorSession(
            provider.GetRequiredService<ILocalizationService>(), _ => null));
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        X68000ViewModel viewModel = scope.ServiceProvider.GetRequiredService<X68000ViewModel>();
        X68000EmulatorSession session = scope.ServiceProvider.GetRequiredService<X68000EmulatorSession>();
        IEmulatorSerialController serial = Assert.IsAssignableFrom<IEmulatorSerialHost>(viewModel).SerialController;

        Assert.True(serial.IsSerialAvailable);
        Assert.True(serial.AttachSerialDevice("stub"));
        Assert.False(session.StepFrame());
        Assert.Equal(SerialRoute.Bytes, session.SerialSocket.Link!.Route);
        Assert.False(serial.UsesLineSettings);

        WriteSccRegister(session, 0xE98005, 0x05, 0x08);
        session.Machine.Bus.WriteByte(0xE98007, (byte)'A', M68kFunctionCode.SupervisorData);
        Assert.Equal([(byte)'A'], factory.Peripheral!.Received);

        WriteSccRegister(session, 0xE98005, 0x03, 0x01);
        factory.Peripheral.QueueInput((byte)'B');
        Assert.False(session.StepFrame());
        Assert.Equal((byte)'B', session.Machine.Bus.ReadByte(0xE98007, M68kFunctionCode.SupervisorData));
    }

    private static void WriteSccRegister(X68000EmulatorSession session, uint address, byte register, byte value)
    {
        session.Machine.Bus.WriteByte(address, register, M68kFunctionCode.SupervisorData);
        session.Machine.Bus.WriteByte(address, value, M68kFunctionCode.SupervisorData);
    }

    private sealed class StubSerialFactory : ISerialPeripheralFactory
    {
        public string Id => "stub";
        public string NameKey => "stub";
        public StubSerialPeripheral? Peripheral { get; private set; }
        public ISerialPeripheral Create() => Peripheral = new StubSerialPeripheral();
    }

    private sealed class StubSerialPeripheral : ISerialPeripheral, ISerialTextInput
    {
        private readonly Queue<byte> _input = new();
        public List<byte> Received { get; } = [];
        public string Status => string.Empty;
        public void Receive(byte value) => Received.Add(value);
        public bool TryRead(out byte value) => _input.TryDequeue(out value);
        public bool Send(string text) => false;
        public void QueueInput(byte value) => _input.Enqueue(value);
        public void Dispose() { }
    }

    private sealed class StubGamepad(GamepadState state) : IGamepadInputService
    {
        public GamepadState State { get; set; } = state;
        public Dictionary<int, GamepadState> StatesBySlot { get; } = [];
        public GamepadState GetState(int slotIndex, double deadzone = 0.12) =>
            StatesBySlot.TryGetValue(slotIndex, out GamepadState s) ? s : State;
        public IReadOnlyList<int> GetConnectedSlots() => State.IsConnected ? [State.SlotIndex] : [];
        public bool SetVibration(int slotIndex, double leftMotor, double rightMotor) => false;
    }

    private static string WriteFixture(byte[] data)
    {
        string path = Path.Combine(Path.GetTempPath(), $"x68000-{Guid.NewGuid():N}.rom");
        File.WriteAllBytes(path, data);
        return path;
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => GetString(key);
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => key;
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }
    private sealed class StubSettings : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged;
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) { Current=settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) { Current=updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current=UserSettings.CreateDefault(AppTheme.System));
    }
}
