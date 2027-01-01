using System.IO;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Machines.AtariSt;
using WpfApp4.Modules.AtariSt;
using WpfApp4.Modules.AtariSt.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.AtariSt.Tests;

public sealed class AtariStSessionTests
{
    [Fact]
    public void RuntimeViewModelAcceptsHostKeysAndCommandText()
    {
        StubLocalization localization = new();
        using AtariStEmulatorSession session = new(localization, _ => null);
        using AtariStViewModel viewModel = new(session, new StubUserSettingsService(), localization);

        Assert.True(viewModel.PowerOn());
        IConsoleKeyHandler keyboard = Assert.IsAssignableFrom<IConsoleKeyHandler>(viewModel);
        Assert.True(keyboard.HandleKeyDown(Key.A, ModifierKeys.None));
        keyboard.HandleKeyUp(Key.A);
        Assert.True(viewModel.SendText("Atari 1\n"));
    }

    [Fact]
    public void RuntimeViewModelExposes68000MemoryDebugger()
    {
        StubLocalization localization = new();
        using AtariStEmulatorSession session = new(localization, _ => null);
        using AtariStViewModel viewModel = new(session, new StubUserSettingsService(), localization);
        IEmulatorDebuggerController debugger = Assert.IsAssignableFrom<IEmulatorDebuggerController>(viewModel);

        Assert.Equal("Motorola 68000", debugger.CpuArchitecture);
        Assert.Equal(0x00FF_FFFFu, debugger.MaximumDebugAddress);
        Assert.NotEmpty(debugger.ReadRegisters());
        Assert.Equal(16, debugger.ReadMemory(0, 16).Length);
        Assert.NotEmpty(debugger.DisassembleAt(0, 1));
        Assert.True(debugger.ToggleBreakpoint(0x1000));
        Assert.Contains(0x1000u, debugger.GetBreakpoints());
    }

    [Fact]
    public void SessionRunsRendersProfileSwitchesAndSerializesState()
    {
        using AtariStEmulatorSession session = new(new StubLocalization(), _ => null);
        Assert.Equal("Motorola 68000", session.CpuArchitecture);
        Assert.Equal(13, session.Profiles.Count);
        Assert.Contains(session.Profiles, p => p.Id == "st-1040-pal-hdd");
        Assert.Contains(session.Profiles, p => p.Id == "st-520-ntsc");
        Assert.Contains(session.Profiles, p => p.Id == "st-mega-4-hdd");
        Assert.Contains(session.Profiles, p => p.Id == "st-1040-tos162");
        Assert.Contains(session.Profiles, p => p.Id == "st-1040-tos206");
        Assert.Contains(session.Profiles, p => p.Id == "st-1040-tos206-hdd");
        Assert.Contains(session.Profiles, p => p.Id == "st-mega-4-tos206-hdd");
        Assert.False(session.HasRom);
        Assert.False(session.StepFrame());
        Assert.InRange(session.TotalCycles, 160_400, 160_500);
        uint[] pixels = new uint[640 * 400]; long version = -1;
        Assert.True(session.TryRender(ref version, pixels));
        byte[] save = session.SaveState();
        long cyclesAtSave = session.TotalCycles;
        session.StepFrame(); session.LoadState(save);
        Assert.Equal(cyclesAtSave, session.TotalCycles);
        Assert.True(session.SelectProfile("st-1040-mono"));
        Assert.Equal(71, session.FramesPerSecond);
        Assert.Equal("st-1040-mono", session.SelectedProfileId);
        Assert.True(session.TypeText("Atari 1\n"));
    }

    [Fact]
    public void WritableDiskIsExclusiveAndEjectKeepsHostFile()
    {
        string path = Path.Combine(Path.GetTempPath(), $"atarist-{Guid.NewGuid():N}.st");
        File.WriteAllBytes(path, new byte[80 * 2 * 9 * 512]);
        try
        {
            using AtariStEmulatorSession first = new(new StubLocalization(), _ => null);
            using AtariStEmulatorSession second = new(new StubLocalization(), _ => null);
            Assert.True(first.InsertDisk(path));
            Assert.Contains(first.MediaInUse, media => media.Slot == "disk-0" && media.Writable);
            Assert.True(first.SelectProfile("st-1040-pal"));
            Assert.Equal(Path.GetFullPath(path), first.MountedDiskPath);
            Assert.False(second.InsertDisk(path));
            Assert.NotNull(second.LastError);
            Assert.True(first.EjectDisk());
            Assert.Null(first.MountedDiskPath);
            Assert.Equal(80 * 2 * 9 * 512, new FileInfo(path).Length);
            Assert.True(second.InsertDisk(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AcsiMediaUsesSeparateExclusiveSlotAndOlderStatesRestoreWithoutIt()
    {
        string path = Path.Combine(Path.GetTempPath(), $"atarist-{Guid.NewGuid():N}.img");
        File.WriteAllBytes(path, new byte[512 * 4]);
        try
        {
            using AtariStEmulatorSession first = new(new StubLocalization(), _ => null);
            using AtariStEmulatorSession second = new(new StubLocalization(), _ => null);
            byte[] oldState = first.SaveState();
            using (JsonDocument document = JsonDocument.Parse(oldState))
            {
                Dictionary<string, JsonElement> properties = document.RootElement.EnumerateObject().Where(p => p.Name != "AcsiPath" && p.Name != "AcsiWritable").ToDictionary(p => p.Name, p => p.Value.Clone());
                first.LoadState(JsonSerializer.SerializeToUtf8Bytes(properties));
            }
            Assert.True(first.InsertAcsiDisk(path));
            Assert.Contains(first.MediaInUse, media => media.Slot == "acsi-0" && media.Writable);
            Assert.False(second.InsertAcsiDisk(path));
            var acsiField = typeof(AtariStEmulatorSession).GetField("_acsiDisk", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            AtariStAcsiDiskImage mounted = (AtariStAcsiDiskImage)acsiField.GetValue(first)!;
            Assert.True(mounted.TryWriteSector(0, Enumerable.Repeat((byte)0x22, 512).ToArray()));
            byte[] state = first.SaveState();
            byte[] originalContents;
            using (JsonDocument saved = JsonDocument.Parse(state)) originalContents = Convert.FromBase64String(saved.RootElement.GetProperty("AcsiContents").GetString()!);
            File.WriteAllBytes(path, Enumerable.Repeat((byte)0xCC, 512 * 4).ToArray());
            Assert.True(first.EjectAcsiDisk());
            first.LoadState(state);
            Assert.Contains(first.MediaInUse, media => media.Slot == "acsi-0");
            using (JsonDocument restored = JsonDocument.Parse(first.SaveState()))
                Assert.Equal(originalContents, Convert.FromBase64String(restored.RootElement.GetProperty("AcsiContents").GetString()!));
            Assert.True(first.EjectAcsiDisk());
            Assert.Contains(".conflict-", first.LastError);
            Assert.True(first.EjectAcsiDisk());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ViewModelMediaErrorUsesAttemptedPathWhenDiskIsInUse()
    {
        string pathA = Path.Combine(Path.GetTempPath(), $"atarist-a-{Guid.NewGuid():N}.st");
        string pathB = Path.Combine(Path.GetTempPath(), $"atarist-b-{Guid.NewGuid():N}.st");
        File.WriteAllBytes(pathA, new byte[80 * 2 * 9 * 512]);
        File.WriteAllBytes(pathB, new byte[80 * 2 * 9 * 512]);
        try
        {
            using AtariStEmulatorSession first = new(new StubLocalization(), _ => null);
            using AtariStEmulatorSession second = new(new StubLocalization(), _ => null);
            using AtariStViewModel vm = new(second, new StubUserSettingsService(), new StubLocalization());
            Assert.True(first.InsertDisk(pathA));

            // Attempt with no disk mounted in second: must describe pathA, not null/raw key.
            Assert.False(vm.InsertDisk(pathA));
            Assert.Equal($"{MediaInUseException.MessageKey}:{Path.GetFileName(pathA)}", vm.MediaError);

            // Mount pathB in second, then attempt pathA: must describe pathA, not previous pathB.
            Assert.True(vm.InsertDisk(pathB));
            Assert.False(vm.InsertDisk(pathA));
            Assert.Equal($"{MediaInUseException.MessageKey}:{Path.GetFileName(pathA)}", vm.MediaError);

            // MCP reads the mounted disk from the runtime status.
            Assert.Equal(pathB, vm.GetStatus().MountedDiskPath);
            Assert.True(vm.EjectDisk());
            Assert.Null(vm.GetStatus().MountedDiskPath);
        }
        finally
        {
            File.Delete(pathA);
            File.Delete(pathB);
        }
    }

    [Fact]
    public void HostMouseSendsScaledRelativePacketsWithBothButtons()
    {
        using AtariStEmulatorSession session = new(new StubLocalization(), _ => null);
        using AtariStViewModel vm = new(session, new StubUserSettingsService(), new StubLocalization());
        Assert.False(vm.HostMouseActive); // powered off

        // Low resolution: two picture pixels are one mouse count; the halves carry over.
        vm.HostMouseMove(3, 5);
        vm.HostMouseMove(1, -1);
        vm.HostMouseButtons(true, false);
        vm.HostMouseButtons(true, true);
        vm.HostMouseButtons(false, false);

        Assert.Equal(
            new byte[] { 0xF8, 1, 2, 0xF8, 1, 0, 0xFA, 0, 0, 0xFB, 0, 0, 0xF8, 0, 0 },
            ReadIkbdQueue(session));
    }

    [Fact]
    public void MfpSerialPortUsesTimerDForFramesAndMapsAtariHandshakeLines()
    {
        Mfp68901 mfp = new();
        mfp.Write(0x12, 2);
        mfp.Write(0x0E, 1);
        mfp.Write(0x14, 0x88); // 9600 baud, asynchronous 8N1.
        mfp.Write(0x15, 1);
        mfp.Write(0x16, 1);
        byte psgPortA = 0xE7; // Active-low RTS and DTR.
        using AtariStSerialPort port = new();
        port.Bind(mfp, () => psgPortA);
        port.FarSettings = new SerialLineSettings(9600);
        port.SetDeviceLines(new SerialDeviceLines(true, true, true, true));
        Assert.Equal(0x00, mfp.GpipInput & 0x46); // DCD/CTS/RI asserted low.
        Assert.Equal(new SerialControlLines(true, true), port.ComputerLines);

        SerialByte? fromComputer = null;
        port.FarReceived += value => fromComputer = value;
        Assert.True(port.TrySendToComputer(0x41));
        mfp.Write(0x17, 0x42);
        mfp.Advance(10_000);

        Assert.Equal(0x41, mfp.Read(0x17)); // Incoming bytes complete on Timer D baud clocks.
        Assert.Equal(new SerialByte(0x42, false, false), fromComputer);
        port.WirePlug = true;
        mfp.Write(0x17, 0x52);
        mfp.Advance(20_000);
        Assert.Equal(0x52, mfp.Read(0x17)); // The panel's loopback wire returns TX through the USART RX frame path.
        port.SetDeviceLines(null);
        Assert.Equal(0x46, mfp.GpipInput & 0x46); // Open pins are inactive high.
    }

    [Fact]
    public void MfpSerialPortReportsParityMismatchAfterTheReceivedCharacterTime()
    {
        Mfp68901 mfp = new();
        mfp.Write(0x12, 2);
        mfp.Write(0x0E, 1);
        mfp.Write(0x14, 0xAE); // asynchronous 7E1, USART clock /16.
        mfp.Write(0x15, 1);
        using AtariStSerialPort port = new();
        port.Bind(mfp, () => 0xFF);
        port.FarSettings = new SerialLineSettings(9600, 7, SerialParity.Odd, 1);

        Assert.True(port.TrySendToComputer(0x41));
        mfp.Advance(7_000);

        Assert.Equal(0, mfp.Read(0x15) & 0xA0); // Character has not completed yet.
        mfp.Advance(2_000);
        Assert.Equal(0x41, mfp.Read(0x17));
        Assert.Equal(0x20, mfp.Read(0x15) & 0x20); // Wrong parity is latched in RSR.
    }

    [Fact]
    public void KeyboardMapCoversLettersDigitsFunctionKeysAndEveryMappedSpecialKey()
    {
        foreach (Key key in Enumerable.Range((int)Key.A, (int)Key.Z - (int)Key.A + 1)
                     .Concat(Enumerable.Range((int)Key.D0, 10))
                     .Concat(Enumerable.Range((int)Key.NumPad0, 10))
                     .Concat(Enumerable.Range((int)Key.F1, 10))
                     .Select(value => (Key)value))
            Assert.True(AtariStKeyboardMap.TryGetScancode(key, out _), $"{key} is missing from the Atari keyboard map.");

        Key[] specialKeys =
        [
            Key.Escape, Key.Back, Key.Tab, Key.Enter, Key.Return, Key.LeftCtrl, Key.RightCtrl, Key.LeftShift, Key.RightShift,
            Key.LeftAlt, Key.RightAlt, Key.CapsLock, Key.Space, Key.Home, Key.Clear, Key.Up, Key.Left, Key.Right, Key.Down,
            Key.Insert, Key.Delete, Key.Help, Key.OemTilde, Key.OemMinus, Key.OemPlus, Key.OemPipe,
            Key.OemOpenBrackets, Key.OemCloseBrackets, Key.OemSemicolon, Key.OemQuotes, Key.OemComma, Key.OemPeriod,
            Key.OemQuestion, Key.Multiply, Key.Add, Key.Subtract, Key.Divide, Key.Decimal
        ];
        foreach (Key key in specialKeys)
            Assert.True(AtariStKeyboardMap.TryGetScancode(key, out _), $"{key} is missing from the Atari keyboard map.");

        Assert.True(AtariStKeyboardMap.TryGetScancode(Key.A, out byte a));
        Assert.Equal(0x1E, a);
        Assert.True(AtariStKeyboardMap.TryGetScancode(Key.OemQuestion, out byte slash));
        Assert.Equal(0x35, slash);
        Assert.True(AtariStKeyboardMap.TryGetScancode(Key.NumPad9, out byte keypad9));
        Assert.Equal(0x69, keypad9);
        Assert.True(AtariStKeyboardMap.TryGetScancode(Key.F10, out byte f10));
        Assert.Equal(0x44, f10);
    }

    [Fact]
    public void HostMouseEnteringBringsTheGuestPointerUnderIt()
    {
        using AtariStEmulatorSession session = new(new StubLocalization(), _ => null);
        using AtariStViewModel vm = new(session, new StubUserSettingsService(), new StubLocalization());

        vm.HostMouseSync(320, 200); // guest pixel (160,100) of 320x200

        // Into the bottom-right corner (320,200 clamps at 319,199), then back by (-159,-99).
        Assert.Equal(
            new byte[] { 0xF8, 127, 127, 0xF8, 127, 73, 0xF8, 66, 0, 0xF8, 0x81, 0x9D, 0xF8, 0xE0, 0 },
            ReadIkbdQueue(session));
    }

    [Fact]
    public void HostMouseEnteringWithAHeldButtonDoesNotDragThePointerAway()
    {
        using AtariStEmulatorSession session = new(new StubLocalization(), _ => null);
        using AtariStViewModel vm = new(session, new StubUserSettingsService(), new StubLocalization());
        vm.HostMouseButtons(true, false);

        vm.HostMouseSync(320, 200);

        Assert.Equal(new byte[] { 0xFA, 0, 0 }, ReadIkbdQueue(session));
    }

    [Theory]
    [InlineData(0, 2, 2)]
    [InlineData(1, 1, 2)]
    [InlineData(2, 1, 1)]
    public void MousePixelScaleFollowsTheShifterResolution(int resolution, int x, int y) =>
        Assert.Equal((x, y), AtariStEmulatorSession.PixelsPerMouseCount(resolution));

    private static byte[] ReadIkbdQueue(AtariStEmulatorSession session)
    {
        using JsonDocument state = JsonDocument.Parse(session.SaveState());
        return state.RootElement.GetProperty("Machine").GetProperty("Bus").GetProperty("Ikbd").GetProperty("Receive").GetBytesFromBase64();
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key;
        public string Format(string key, params object[] args) => $"{key}:{string.Join(",", args)}";
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) => CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
    }

    private sealed class StubUserSettingsService : IUserSettingsService
    {
        public UserSettings Current { get; private set; } = UserSettings.CreateDefault(AppTheme.System);
        public string SettingsFilePath => string.Empty;
        public event EventHandler<UserSettings>? SettingsChanged { add { } remove { } }
        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current);
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) { Current = settings; return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) { Current = updater(Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }

    [Fact]
    public void HostGamepadForPortRoutesMultipleSlotsAndPreservesRemoteJoystick()
    {
        StubUserSettingsService settings = new();
        _ = settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["atarist"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });
        FakeGamepad gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadLeft, 0, 0, 0, 0, 0, 0);

        using AtariStEmulatorSession session = new(new StubLocalization(), _ => null);
        using AtariStViewModel vm = new(session, settings, new StubLocalization(), gamepadInputService: gamepad);

        Assert.True(vm.SetJoystick(1, up: false, down: false, left: false, right: false, fire: true));
        _ = session.StepFrame();

        Assert.Equal(JoystickButtons.Up | JoystickButtons.Fire, session.GetJoystick(0));
        Assert.Equal(JoystickButtons.Left | JoystickButtons.Fire, session.GetJoystick(1));
    }

    [Fact]
    public void RearPanelPortsAndAcsiDiskPropertiesWorkCorrectly()
    {
        string acsiPath = Path.Combine(Path.GetTempPath(), $"atarist-acsi-vm-{Guid.NewGuid():N}.img");
        File.WriteAllBytes(acsiPath, new byte[512]);
        try
        {
            StubLocalization localization = new();
            using AtariStEmulatorSession session = new(localization, _ => null);
            using AtariStViewModel vm = new(session, new StubUserSettingsService(), localization);

            IEmulatorPortsController ports = Assert.IsAssignableFrom<IEmulatorPortsController>(vm);
            MachinePortDescriptor floppyExt = Assert.Single(ports.RearPanelPorts, p => p.Id == "floppy-ext");
            Assert.True(floppyExt.IsAvailable);

            MachinePortDescriptor steJoy = Assert.Single(ports.RearPanelPorts, p => p.Id == "ste-joy");
            MachinePortDescriptor steAudio = Assert.Single(ports.RearPanelPorts, p => p.Id == "ste-audio");
            Assert.False(steJoy.IsAvailable);
            Assert.False(steAudio.IsAvailable);

            Assert.False(vm.IsAcsiDiskInserted);
            Assert.Equal("AtariSt_NoAcsiDisk", vm.AcsiDiskName);

            List<string?> changed = [];
            vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            Assert.True(vm.InsertDisk(acsiPath, 1));
            Assert.True(vm.IsAcsiDiskInserted);
            Assert.Equal(Path.GetFileName(acsiPath), vm.AcsiDiskName);
            Assert.Contains(nameof(AtariStViewModel.IsAcsiDiskInserted), changed);
            Assert.Contains(nameof(AtariStViewModel.AcsiDiskName), changed);

            changed.Clear();
            Assert.True(vm.EjectDisk(1));
            Assert.False(vm.IsAcsiDiskInserted);
            Assert.Equal("AtariSt_NoAcsiDisk", vm.AcsiDiskName);
            Assert.Contains(nameof(AtariStViewModel.IsAcsiDiskInserted), changed);
            Assert.Contains(nameof(AtariStViewModel.AcsiDiskName), changed);
        }
        finally
        {
            File.Delete(acsiPath);
        }
    }

    [Fact]
    public void FloppyBInsertAndEjectUpdateSessionAndViewModelState()
    {
        string pathA = Path.Combine(Path.GetTempPath(), $"atarist-fa-{Guid.NewGuid():N}.st");
        string pathB = Path.Combine(Path.GetTempPath(), $"atarist-fb-{Guid.NewGuid():N}.st");
        File.WriteAllBytes(pathA, new byte[80 * 2 * 9 * 512]);
        File.WriteAllBytes(pathB, new byte[80 * 2 * 9 * 512]);
        try
        {
            StubLocalization localization = new();
            using AtariStEmulatorSession session = new(localization, _ => null);
            using AtariStViewModel vm = new(session, new StubUserSettingsService(), localization);

            Assert.False(vm.IsFloppyBInserted);
            Assert.Equal("AtariSt_NoFloppyB", vm.FloppyBDiskName);

            Assert.True(vm.InsertDisk(pathA));
            Assert.True(vm.InsertFloppyB(pathB));
            Assert.True(vm.IsDiskInserted);
            Assert.True(vm.IsFloppyBInserted);
            Assert.Equal(Path.GetFileName(pathB), vm.FloppyBDiskName);
            Assert.Equal(Path.GetFullPath(pathB), session.MountedFloppyBDiskPath);
            Assert.Contains(session.MediaInUse, m => m.Slot == "disk-1" && m.Path == Path.GetFullPath(pathB));

            byte[] saved = session.SaveState();
            Assert.True(vm.EjectFloppyB());
            Assert.False(vm.IsFloppyBInserted);
            Assert.Equal("AtariSt_NoFloppyB", vm.FloppyBDiskName);

            session.LoadState(saved);
            Assert.Equal(Path.GetFullPath(pathB), session.MountedFloppyBDiskPath);
        }
        finally
        {
            File.Delete(pathA);
            File.Delete(pathB);
        }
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
