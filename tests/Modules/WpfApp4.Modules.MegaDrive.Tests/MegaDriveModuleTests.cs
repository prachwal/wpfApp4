using System.IO;
using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Modules.MegaDrive;
using WpfApp4.Modules.MegaDrive.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.MegaDrive.Tests;

public sealed class MegaDriveModuleTests
{
    [Fact]
    public void ModuleRegistersScopedRuntimeAndCartridgeContractsAndStateRoundTrips()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        new MegaDriveModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IEmulatorRuntimeController runtime = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        IEmulatorCartridgeController cartridge = scope.ServiceProvider.GetRequiredService<IEmulatorCartridgeController>();
        MegaDriveEmulatorSession session = scope.ServiceProvider.GetRequiredService<MegaDriveEmulatorSession>();

        Assert.Equal("megadrive", runtime.MachineId);
        Assert.Same(scope.ServiceProvider.GetRequiredService<MegaDriveViewModel>(), runtime);
        Assert.Same(runtime, cartridge);
        Assert.Equal("Motorola 68000 + Zilog Z80", ((MegaDriveViewModel)runtime).CpuArchitecture);
        Assert.True(((MegaDriveViewModel)runtime).Debugger.HasDebugTargetSelector);
        Assert.Equal(2, session.Profiles.Count);
        byte[] state = session.SaveState();
        session.Reset();
        session.LoadState(state);
        Assert.Equal("megadrive-ntsc", session.SelectedProfileId);
    }

    [Fact]
    public void DebuggerCanSelectAndStepZ80WithoutMixingCpuBreakpoints()
    {
        string rom = WriteZ80EnabledRom();
        try
        {
            using MegaDriveEmulatorSession session = new(new StubLocalization());
            Assert.True(session.InsertCartridge(rom));
            Assert.Equal(2, session.DebugTargets.Count);
            Assert.Equal("68000", session.SelectedDebugTargetId);
            Assert.True(session.ToggleBreakpoint(0x1234));
            Assert.True(session.SelectDebugTarget("Z80"));
            Assert.Equal(0xFFFFu, session.SelectedMaximumDebugAddress);
            Assert.Empty(session.GetBreakpoints());
            Assert.True(session.ToggleBreakpoint(0x1234));
            Assert.Equal([0x1234u], session.GetBreakpoints());
            Assert.Contains(session.ReadRegisters(), register => register.Name == "AF");
            Assert.Equal((byte)0, session.ReadMemory(0, 1)[0]);
            Assert.Contains("NOP", session.DisassembleAt(0, 1));

            uint pc = Assert.Single(session.ReadRegisters(), register => register.Name == "PC").Value;
            session.StepInstruction();
            Assert.NotEqual(pc, Assert.Single(session.ReadRegisters(), register => register.Name == "PC").Value);

            Assert.True(session.SelectDebugTarget("68000"));
            Assert.Equal(0xFF_FFFFu, session.SelectedMaximumDebugAddress);
            Assert.Equal([0x1234u], session.GetBreakpoints());
            Assert.False(session.SelectDebugTarget("invalid"));
        }
        finally { File.Delete(rom); }
    }

    private static string WriteZ80EnabledRom()
    {
        string path = Path.Combine(Path.GetTempPath(), $"megadrive-z80-{Guid.NewGuid():N}.bin");
        byte[] image = new byte[0x8000];
        image[1] = 0xFF; image[6] = 2;
        byte[] program = [0x33, 0xFC, 0x00, 0x01, 0x00, 0xA1, 0x12, 0x00, 0x60, 0xFE];
        program.CopyTo(image, 0x200);
        File.WriteAllBytes(path, image);
        return path;
    }

    // A cartridge whose header declares 512 bytes of SRAM at $200000 and whose program does ADDQ.B #1,$200000 once.
    private static string WriteSramRom()
    {
        string path = Path.Combine(Path.GetTempPath(), $"megadrive-sram-{Guid.NewGuid():N}.bin");
        byte[] image = new byte[0x8000];
        image[1] = 0xFF; image[6] = 2;
        image[0x1B0] = (byte)'R'; image[0x1B1] = (byte)'A';
        image[0x1B4] = 0x00; image[0x1B5] = 0x20; image[0x1B6] = 0x00; image[0x1B7] = 0x00;
        image[0x1B8] = 0x00; image[0x1B9] = 0x20; image[0x1BA] = 0x01; image[0x1BB] = 0xFF;
        byte[] program = [0x52, 0x39, 0x00, 0x20, 0x00, 0x00, 0x60, 0xFE];
        program.CopyTo(image, 0x200);
        File.WriteAllBytes(path, image);
        return path;
    }

    private static void RunFrames(MegaDriveEmulatorSession session, int frames)
    { for (int i = 0; i < frames; i++) session.StepFrame(); }

    [Fact]
    public void SramIsSavedBesideTheRomOnEjectAndLoadedWhenTheCartridgeIsInsertedAgain()
    {
        string rom = WriteSramRom(); string srm = Path.ChangeExtension(rom, ".srm");
        try
        {
            using (MegaDriveEmulatorSession first = new(new StubLocalization()))
            {
                Assert.True(first.InsertCartridge(rom));
                RunFrames(first, 2);
                Assert.Equal(1, first.ReadMemory(0x200000, 1)[0]);
                Assert.False(File.Exists(srm)); // written when idle for two seconds, on eject or on dispose
                Assert.True(first.EjectCartridge());
            }
            byte[] saved = File.ReadAllBytes(srm);
            Assert.Equal(0x200, saved.Length);
            Assert.Equal(1, saved[0]);
            using MegaDriveEmulatorSession second = new(new StubLocalization());
            Assert.True(second.InsertCartridge(rom));
            Assert.Equal(1, second.ReadMemory(0x200000, 1)[0]); // loaded before the program runs
            RunFrames(second, 2);
            Assert.Equal(2, second.ReadMemory(0x200000, 1)[0]);
        }
        finally { File.Delete(rom); File.Delete(srm); }
    }

    [Fact]
    public void SramIsWrittenAfterTwoSecondsAndKeptThroughPowerCycle()
    {
        string rom = WriteSramRom(); string srm = Path.ChangeExtension(rom, ".srm");
        try
        {
            using MegaDriveEmulatorSession session = new(new StubLocalization());
            Assert.True(session.InsertCartridge(rom));
            RunFrames(session, 2 * session.FramesPerSecond + 2);
            Assert.Equal(1, File.ReadAllBytes(srm)[0]);
            session.PowerCycle(); // a new machine: the battery keeps what it held
            Assert.Equal(1, session.ReadMemory(0x200000, 1)[0]);
            RunFrames(session, 2);
            Assert.Equal(2, session.ReadMemory(0x200000, 1)[0]);
            session.Dispose(); // flushes the last change
            Assert.Equal(2, File.ReadAllBytes(srm)[0]);
        }
        finally { File.Delete(rom); File.Delete(srm); }
    }

    [Fact]
    public void ChangedOrMismatchedSramFilesAreNeverOverwritten()
    {
        string rom = WriteSramRom(); string srm = Path.ChangeExtension(rom, ".srm");
        string folder = Path.GetDirectoryName(rom)!; string name = Path.GetFileNameWithoutExtension(rom);
        try
        {
            File.WriteAllBytes(srm, [1, 2, 3]); // not 512 bytes: not this cartridge's save
            using (MegaDriveEmulatorSession session = new(new StubLocalization()))
            {
                Assert.True(session.InsertCartridge(rom));
                Assert.Equal(0, session.ReadMemory(0x200000, 1)[0]);
                RunFrames(session, 2);
                Assert.True(session.EjectCartridge());
            }
            Assert.Equal([1, 2, 3], File.ReadAllBytes(srm));
            string conflict = Assert.Single(Directory.GetFiles(folder, $"{name}.conflict-*.srm"));
            Assert.Equal(1, File.ReadAllBytes(conflict)[0]);
            File.Delete(conflict);

            File.Delete(srm);
            using MegaDriveEmulatorSession other = new(new StubLocalization());
            Assert.True(other.InsertCartridge(rom));
            File.WriteAllBytes(srm, new byte[0x200]); // someone else wrote the file while it was in the drive
            RunFrames(other, 2);
            Assert.True(other.EjectCartridge());
            Assert.Equal(0, File.ReadAllBytes(srm)[0]);
            Assert.Equal(1, File.ReadAllBytes(Assert.Single(Directory.GetFiles(folder, $"{name}.conflict-*.srm")))[0]);
        }
        finally
        {
            File.Delete(rom); File.Delete(srm);
            foreach (string leftover in Directory.GetFiles(folder, $"{name}.conflict-*.srm")) File.Delete(leftover);
        }
    }

    [Fact]
    public void SramFileOfAnotherMachineBlocksInsertingTheSameCartridgeTwice()
    {
        string rom = WriteSramRom(); string srm = Path.ChangeExtension(rom, ".srm");
        try
        {
            using MegaDriveEmulatorSession first = new(new StubLocalization());
            using MegaDriveEmulatorSession second = new(new StubLocalization());
            Assert.True(first.InsertCartridge(rom));
            Assert.False(second.InsertCartridge(rom)); // the SRAM file is writable: one machine at a time
        }
        finally { File.Delete(rom); File.Delete(srm); }
    }

    [Fact]
    public void CartridgeInsertUsesReadOnlyMediaOwnershipAndSaveStateRestoresIt()
    {
        string path = Path.Combine(Path.GetTempPath(), $"megadrive-{Guid.NewGuid():N}.bin");
        byte[] image = new byte[0x8000];
        image[1] = 0xFF; image[4] = 0; image[5] = 0; image[6] = 2;
        image[0x200] = 0x60; image[0x201] = 0xFE;
        File.WriteAllBytes(path, image);
        try
        {
            using MegaDriveEmulatorSession session = new(new StubLocalization());
            Assert.True(session.InsertCartridge(path));
            Assert.True(session.IsCartridgeInserted);
            Assert.Equal(new MediaUse("cartridge", path, false), Assert.Single(session.MediaInUse));
            Assert.False(session.StepFrame());
            Assert.True(session.TotalCycles > 0);
            byte[] state = session.SaveState();
            Assert.True(session.EjectCartridge());
            session.LoadState(state);
            Assert.True(session.IsCartridgeInserted);
            Assert.Equal(path, session.CartridgePath);
        }
        finally { File.Delete(path); }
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
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default) { Current = settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default) { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }

    [Fact]
    public void HostGamepadForPortRoutesMultipleSlotsToPort1AndPort2Simultaneously()
    {
        StubSettings settings = new();
        _ = settings.SaveAsync(settings.Current with
        {
            ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
            {
                ["megadrive"] =
                [
                    new GamepadPortAssignment(1, 0),
                    new GamepadPortAssignment(2, 1)
                ]
            }
        });
        FakeGamepad gamepad = new();
        gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp | GamepadButtons.A | GamepadButtons.Start, 0, 0, 0, 0, 0, 0);
        gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight | GamepadButtons.X | GamepadButtons.B, 0, 0, 0, 0, 0, 0);

        using MegaDriveEmulatorSession session = new(new StubLocalization());
        using MegaDriveViewModel vm = new(session, settings, new StubLocalization(), gamepadInputService: gamepad);
        string rom = WriteZ80EnabledRom();
        try
        {
            Assert.True(vm.InsertCartridge(rom));
            _ = vm.SetJoystick(2, up: false, down: true, left: false, right: false, fire: false);
            _ = session.StepFrame();

            // Port 1: Up (1) | B/A (16) | Start (128) = 145
            Assert.Equal((ushort)(1 | 16 | 128), session.GetPortButtons(1));
            // Port 2: remote Down (2) | gamepad Right (8) | A/X (64) | C/B (32) = 106
            Assert.Equal((ushort)(2 | 8 | 64 | 32), session.GetPortButtons(2));
        }
        finally { File.Delete(rom); }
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
