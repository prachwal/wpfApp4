using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Configuration;
using WpfApp4.Behaviors;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Macintosh;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Modules.Macintosh;
using WpfApp4.Modules.Macintosh.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Macintosh.Tests;

public sealed class MacintoshModuleTests
{
    [Theory]
    [InlineData(Key.O, 0x3F)]
    [InlineData(Key.D1, 0x25)]
    [InlineData(Key.OemQuestion, 0x59)]
    [InlineData(Key.LeftAlt, 0x75)]
    public void HostKeyboardMapUsesClassicM0110Keycodes(Key key, byte expected)
    {
        Assert.True(MacintoshKeyboardMap.TryGetKeyCode(key, out byte actual));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void HostKeyboardSendsM0110DownAndUpCodesAndReleasesSharedModifiersOnce()
    {
        StubLocalization localization = new();
        using MacintoshEmulatorSession session = new(localization, _ => null);
        using MacintoshViewModel viewModel = new(session, new StubSettings(), localization);
        IConsoleKeyHandler keyboard = Assert.IsAssignableFrom<IConsoleKeyHandler>(viewModel);

        Assert.True(keyboard.HandleKeyDown(Key.LeftShift, ModifierKeys.None));
        Assert.True(keyboard.HandleKeyDown(Key.RightShift, ModifierKeys.Shift));
        Assert.True(keyboard.HandleKeyDown(Key.A, ModifierKeys.Shift));
        keyboard.HandleKeyUp(Key.A);
        keyboard.HandleKeyUp(Key.LeftShift);
        keyboard.HandleKeyUp(Key.RightShift);

        Assert.Collection(
            [ReadKeyboardReply(session.Machine), ReadKeyboardReply(session.Machine), ReadKeyboardReply(session.Machine), ReadKeyboardReply(session.Machine)],
            value => Assert.Equal((byte)0x71, value),
            value => Assert.Equal((byte)0x01, value),
            value => Assert.Equal((byte)0x81, value),
            value => Assert.Equal((byte)0xF1, value));
    }

    [Fact]
    public void RuntimeViewModelExposes68000MemoryDebugger()
    {
        StubLocalization localization = new();
        using MacintoshEmulatorSession session = new(localization, _ => null);
        using MacintoshViewModel viewModel = new(session, new StubSettings(), localization);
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
    public void DisplayOptionsExposeSharedScanlinesAndAspectScaling()
    {
        StubLocalization localization = new();
        using MacintoshEmulatorSession session = new(localization, _ => null);
        using MacintoshViewModel viewModel = new(session, new StubSettings(), localization);
        IEmulatorDisplayOptions display = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(viewModel);

        display.ShowScanlines = true;
        display.ScalingMode = MonitorScalingMode.Fit;

        Assert.True(display.ShowScanlines);
        Assert.Equal(MonitorScalingMode.Fit, display.ScalingMode);
    }

    [Fact]
    public void ModuleRegistersScopedRuntimeControllerAndSessionRestoresSnapshot()
    {
        StubLocalization localization = new();
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService>(localization);
        new MacintoshModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        IEmulatorRuntimeController controller = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        MacintoshEmulatorSession session = scope.ServiceProvider.GetRequiredService<MacintoshEmulatorSession>();

        Assert.Equal("macintosh", controller.MachineId);
        Assert.Equal("Motorola 68000", ((MacintoshViewModel)controller).CpuArchitecture);
        Assert.IsAssignableFrom<IHostMouseSink>(controller);
        Assert.IsAssignableFrom<IEmulatorSerialHost>(controller);
        Assert.True(((IEmulatorSerialHost)controller).SerialController.IsSerialAvailable);
        Assert.Same(scope.ServiceProvider.GetRequiredService<MacintoshViewModel>(), controller);
        Assert.Equal(3, session.Profiles.Count);
        byte[] state = session.SaveState();
        session.Reset();
        session.LoadState(state);
        Assert.Equal("mac-128k", session.SelectedProfileId);
    }

    [Fact]
    public void HasRomCachesProbeUntilProfileChangeOrPowerCycle()
    {
        int calls = 0;
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => { calls++; return null; });
        Assert.Equal(1, calls);
        Assert.False(session.HasRom);
        Assert.False(session.HasRom);
        Assert.Equal(1, calls);
        Assert.True(session.SelectProfile("mac-plus"));
        Assert.False(session.HasRom);
        Assert.Equal(2, calls);
        session.PowerCycle();
        Assert.Equal(3, calls);
    }

    [Fact]
    public void TypeTextQueuesSupportedKeyboardCharactersAndRejectsUnsupportedOnes()
    {
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
        Assert.True(session.TypeText("aA0\r"));
        Assert.False(session.TypeText("a🙂"));
    }

    [Fact]
    public void MouseInputIsAcceptedWithoutRom()
    {
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
        Assert.False(session.HasRom);
        Assert.True(session.SetMouse(4, -3, leftButton: true));
    }

    [Fact]
    public void SerialPanelRoutesChannelATransmitAndQueuesReceiveUntilSccCanAcceptIt()
    {
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
        StubSerialFactory factory = new();
        SerialLink link = new([factory]);
        session.SerialSocket.Link = link;
        Assert.True(link.Attach("stub"));
        Assert.False(session.StepFrame());
        Assert.Equal(SerialRoute.Bytes, link.Route);

        Scc8530 scc = session.Machine.Scc;
        WriteRegister(scc, 0, 5, 0x08);
        scc.WriteData(0, 0x41);
        Assert.Equal(new byte[] { 0x41 }, link.AttachedPeripheral<StubSerialPeripheral>()!.Received);

        WriteRegister(scc, 0, 3, 0x01);
        factory.Peripheral!.QueueInput((byte)'B', (byte)'C');
        Assert.False(session.StepFrame());
        Assert.True(scc.CanReceive(0)); // Both queued bytes were delivered at the frame boundary: the receive FIFO holds three characters.
        Assert.Equal((byte)'B', session.Machine.Bus.Read(MacintoshBus.SccReadBase + 6));
        Assert.Equal((byte)'C', session.Machine.Bus.Read(MacintoshBus.SccReadBase + 6));

        factory.Peripheral!.QueueInput((byte)'1', (byte)'2', (byte)'3', (byte)'4');
        Assert.False(session.StepFrame());
        Assert.False(scc.CanReceive(0)); // Three fit in the FIFO; the fourth waits in the panel queue until the System reads.
        Assert.Equal((byte)'1', session.Machine.Bus.Read(MacintoshBus.SccReadBase + 6));
        Assert.False(session.StepFrame());
        Assert.Equal((byte)'2', session.Machine.Bus.Read(MacintoshBus.SccReadBase + 6));
        Assert.Equal((byte)'3', session.Machine.Bus.Read(MacintoshBus.SccReadBase + 6));
        Assert.Equal((byte)'4', session.Machine.Bus.Read(MacintoshBus.SccReadBase + 6));
    }

    private static void WriteRegister(Scc8530 scc, int channel, byte register, byte value)
    {
        scc.WriteControl(channel, register);
        scc.WriteControl(channel, value);
    }

    private static byte ReadKeyboardReply(MacintoshMachine machine)
    {
        machine.Bus.Write(MacintoshBus.ViaBase + (11u * 0x200), 0x1C);
        machine.Bus.Write(MacintoshBus.ViaBase + (10u * 0x200), 0x10);
        machine.Machine.Idle((int)(MacintoshProfile.CpuClockHz * 400L * 8 / 1_000_000));
        machine.Bus.Write(MacintoshBus.ViaBase + (11u * 0x200), 0x0C);
        machine.Machine.Idle((int)(MacintoshProfile.CpuClockHz * 330L * 8 / 1_000_000));
        return machine.Via.Peek(10);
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
        public List<byte> Received { get; } = [];
        private readonly Queue<byte> _input = new();
        public string Status => "ready";
        public void Receive(byte value) => Received.Add(value);
        public void QueueInput(params byte[] values) { foreach (byte value in values) _input.Enqueue(value); }
        public bool TryRead(out byte value) => _input.TryDequeue(out value);
        public bool Send(string text) => false;
        public void Dispose() { }
    }

    [Fact]
    public void SessionAudioSourceAndWavUseMacintoshSampleRate()
    {
        MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
        Assert.True(((IAudioStreamAvailability)session).HasAudioStream);
        Assert.Equal(22_254, session.SampleRate);
        string path = Path.Combine(Path.GetTempPath(), $"mac-audio-{Guid.NewGuid():N}.wav");
        try
        {
            session.StartWavRecording(path);
            Assert.True(session.IsRecordingWav);
            Assert.False(session.HasRom);
            Assert.False(session.StepFrame());
            Span<short> samples = stackalloc short[MacVideoAudio.SamplesPerFrame];
            Assert.Equal(370, session.ReadSamples(samples));
            Assert.Equal(path, session.StopWavRecording());
            byte[] wav = File.ReadAllBytes(path);
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
            Assert.Equal(22_254, BitConverter.ToInt32(wav, 24));
            Assert.Equal(740, BitConverter.ToInt32(wav, 40));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static string TempDisk(int size = 409600)
    {
        string path = Path.Combine(Path.GetTempPath(), $"mac-{Guid.NewGuid():N}.dsk");
        File.WriteAllBytes(path, new byte[size]);
        return path;
    }

    [Fact]
    public void SessionInsertsAndEjectsAFloppyImageAndReportsItThroughMediaInUse()
    {
        string path = TempDisk();
        try
        {
            using MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
            Assert.True(session.InsertDisk(path));
            Assert.Equal(Path.GetFullPath(path), session.MountedDiskPath);
            Assert.Equal(new MediaUse("disk-0", Path.GetFullPath(path), true), Assert.Single(session.MediaInUse)); // a normal file is claimed for writing
            Assert.NotNull(session.Machine.Drive.Image);
            Assert.True(session.EjectDisk());
            Assert.Null(session.MountedDiskPath); Assert.Empty(session.MediaInUse); Assert.Null(session.Machine.Drive.Image);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SessionRefusesABadImageWithAMessageAndKeepsTheCurrentDisk()
    {
        string good = TempDisk(), bad = TempDisk(1000);
        try
        {
            using MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
            Assert.True(session.InsertDisk(good));
            Assert.False(session.InsertDisk(bad));
            Assert.Contains("409600", session.LastError);
            Assert.Equal(Path.GetFullPath(good), session.MountedDiskPath);
            Assert.False(session.InsertDisk(Path.Combine(Path.GetTempPath(), "no-such-mac-disk.dsk")));
        }
        finally { File.Delete(good); File.Delete(bad); }
    }

    [Fact]
    public void ReadOnlyFileLetsTwoSessionsShareOneImageAndTheDiskSurvivesPowerCycleAndRomEject()
    {
        string path = TempDisk();
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            using MacintoshEmulatorSession first = new(new StubLocalization(), _ => null);
            using MacintoshEmulatorSession second = new(new StubLocalization(), _ => null);
            Assert.True(first.InsertDisk(path)); Assert.True(second.InsertDisk(path)); // write protected: read-only claims coexist
            Assert.True(first.Machine.Drive.WriteProtected);
            first.PowerCycle();
            Assert.NotNull(first.Machine.Drive.Image);
            first.Machine.Drive.Command(0x7); // eject command from the ROM
            Assert.Null(first.MountedDiskPath);
            Assert.NotNull(second.MountedDiskPath);
        }
        finally { File.SetAttributes(path, FileAttributes.Normal); File.Delete(path); }
    }

    [Fact]
    public void WritableFileBelongsToOneSessionAtATime()
    {
        string path = TempDisk();
        try
        {
            using MacintoshEmulatorSession first = new(new StubLocalization(), _ => null);
            using MacintoshEmulatorSession second = new(new StubLocalization(), _ => null);
            Assert.True(first.InsertDisk(path));
            Assert.False(second.InsertDisk(path));
            Assert.Equal(MediaInUseException.MessageKey, second.LastError);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ExternalDriveHasItsOwnDiskClaimAndWriteBack()
    {
        string internalDisk = TempDisk(), externalDisk = TempDisk();
        try
        {
            using MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
            using MacintoshEmulatorSession other = new(new StubLocalization(), _ => null);
            Assert.True(session.InsertDisk(externalDisk, 1));
            Assert.Equal(2, session.DiskDrives.Count);
            Assert.Null(session.DiskDrives[0].Path);
            Assert.Equal(Path.GetFullPath(externalDisk), session.DiskDrives[1].Path);
            Assert.Contains(session.MediaInUse, use => use.Slot == "disk-1");
            Assert.False(other.InsertDisk(externalDisk, 0)); // the file is writable in the external drive of the first session
            Assert.True(session.InsertDisk(internalDisk, 0));
            Assert.Equal(2, session.MediaInUse.Count);

            session.Machine.ExternalDrive.Image!.SetSector(2, 0, 3, new byte[12], Enumerable.Repeat((byte)0x5A, 512).ToArray());
            Assert.True(session.DiskDrives[1].UnsavedChanges);
            Assert.False(session.DiskDrives[0].UnsavedChanges);
            Assert.True(session.SaveDisk(1));
            Assert.Equal(0x5A, File.ReadAllBytes(externalDisk)[SectorOffset(2, 3)]);
            Assert.True(session.EjectDisk(1));
            Assert.Null(session.DiskDrives[1].Path);
            Assert.NotNull(session.DiskDrives[0].Path); // the other drive keeps its disk
            Assert.True(other.InsertDisk(externalDisk, 0)); // and the claim is free again
            Assert.False(session.InsertDisk(externalDisk, 2)); // there are two drives
        }
        finally { File.Delete(internalDisk); File.Delete(externalDisk); }
    }

    private static void ChangeSector(MacintoshEmulatorSession session, byte value)
        => session.Machine.Drive.Image!.SetSector(2, 0, 3, new byte[12], Enumerable.Repeat(value, 512).ToArray());

    private static int SectorOffset(int track, int sector) { int before = 0; for (int t = 0; t < track; t++) before += MacGcr.SectorsInTrack(t); return (before + sector) * 512; }

    [Fact]
    public void UnsavedWritesStayInMemoryUntilSaveEjectOrClose()
    {
        string path = TempDisk(), second = TempDisk(), third = TempDisk();
        try
        {
            int offset = SectorOffset(2, 3);
            using (MacintoshEmulatorSession session = new(new StubLocalization(), _ => null))
            {
                Assert.True(session.InsertDisk(path));
                Assert.False(session.DiskDrives[0].UnsavedChanges);
                ChangeSector(session, 0x5A);
                Assert.True(session.DiskDrives[0].UnsavedChanges);
                Assert.Equal(0, File.ReadAllBytes(path)[offset]); // still the old file
                Assert.True(session.SaveDisk());
                Assert.Equal(0x5A, File.ReadAllBytes(path)[offset]);
                Assert.False(session.DiskDrives[0].UnsavedChanges);
                ChangeSector(session, 0x6B);
                Assert.True(session.InsertDisk(second)); // taking another disk writes the old one first
                Assert.Equal(0x6B, File.ReadAllBytes(path)[offset]);
                ChangeSector(session, 0x7C);
                Assert.True(session.EjectDisk());
                Assert.Equal(0x7C, File.ReadAllBytes(second)[offset]);
                Assert.True(session.InsertDisk(third));
                ChangeSector(session, 0x11);
            } // closing writes what is left
            Assert.Equal(0x11, File.ReadAllBytes(third)[offset]);
        }
        finally { File.Delete(path); File.Delete(second); File.Delete(third); }
    }

    [Fact]
    public void RomEjectWritesTheDiskAndAReadOnlyFileIsNeverWritten()
    {
        string path = TempDisk(), locked = TempDisk();
        File.SetAttributes(locked, FileAttributes.ReadOnly);
        try
        {
            int offset = SectorOffset(2, 3);
            using MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
            Assert.True(session.InsertDisk(path));
            ChangeSector(session, 0x33);
            session.Machine.Drive.Command(0x7); // the ROM ejects the disk
            Assert.Null(session.MountedDiskPath);
            Assert.Equal(0x33, File.ReadAllBytes(path)[offset]);
            Assert.True(session.InsertDisk(locked));
            ChangeSector(session, 0x44); // cannot happen through the drive (it is protected) but the file must stay as it is
            Assert.True(session.SaveDisk());
            Assert.Equal(0, File.ReadAllBytes(locked)[offset]);
        }
        finally { File.Delete(path); File.SetAttributes(locked, FileAttributes.Normal); File.Delete(locked); }
    }

    [Fact]
    public void FileChangedOutsideIsNotOverwrittenAndTheDriveContinuesInAConflictFile()
    {
        string path = TempDisk();
        string? conflict = null;
        try
        {
            int offset = SectorOffset(2, 3);
            using MacintoshEmulatorSession session = new(new StubLocalization(), _ => null);
            Assert.True(session.InsertDisk(path));
            byte[] outside = new byte[409600]; outside[10] = 0x99; // someone else wrote the file meanwhile (also a different length of change time)
            File.WriteAllBytes(path, outside);
            ChangeSector(session, 0x22);
            Assert.True(session.SaveDisk());
            conflict = session.MountedDiskPath;
            Assert.NotEqual(Path.GetFullPath(path), conflict);
            Assert.Contains(".conflict-", conflict);
            Assert.Equal(outside, File.ReadAllBytes(path)); // the other change is intact
            Assert.Equal(0x22, File.ReadAllBytes(conflict!)[offset]);
        }
        finally { File.Delete(path); if (conflict is not null) File.Delete(conflict); }
    }

    [Fact]
    public void ViewModelInsertAndEjectGoThroughTheRuntimeContractAndShowInStatus()
    {
        string path = TempDisk();
        try
        {
            StubLocalization localization = new();
            ServiceCollection services = new();
            services.AddSingleton<IUserSettingsService, StubSettings>();
            services.AddSingleton<ILocalizationService>(localization);
            new MacintoshModule().RegisterServices(services, new ConfigurationBuilder().Build());
            using ServiceProvider provider = services.BuildServiceProvider();
            using IServiceScope scope = provider.CreateScope();
            IEmulatorRuntimeController controller = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
            Assert.True(controller.InsertDisk(path));
            Assert.Equal(Path.GetFullPath(path), controller.GetStatus().MountedDiskPath);
            Assert.False(controller.InsertDisk(path, 1));
            Assert.True(controller.EjectDisk());
            Assert.Null(controller.GetStatus().MountedDiskPath);
        }
        finally { File.Delete(path); }
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => GetString(key);
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => key switch
        {
            "Macintosh_Profile_128K" => "Macintosh 128K",
            "Macintosh_Profile_512K" => "Macintosh 512K",
            "Macintosh_Profile_Plus" => "Macintosh Plus",
            _ => key
        };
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
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        { Current = settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }
}
