using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Amiga;
using WpfApp4.Emu.Machines.Amiga;
using WpfApp4.Modules.Amiga.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.Amiga.Tests;

public sealed class AmigaModuleTests
{
    [Fact]
    public void ModuleRegistersScopedControllerAndMissingRomDisablesGuestExecution()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        services.AddLogging();
        new AmigaModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        AmigaViewModel viewModel = scope.ServiceProvider.GetRequiredService<AmigaViewModel>();
        IEmulatorRuntimeController controller = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        IEmulatorJoystickController joystick = scope.ServiceProvider.GetRequiredService<IEmulatorJoystickController>();
        AmigaEmulatorSession session = scope.ServiceProvider.GetRequiredService<AmigaEmulatorSession>();

        Assert.Same(viewModel, controller);
        Assert.Same(viewModel, joystick);
        Assert.Equal(2, joystick.JoystickPorts.Count);
        Assert.Equal(1, joystick.JoystickPorts[0]);
        Assert.Equal(2, joystick.JoystickPorts[1]);
        Assert.True(joystick.SetJoystick(2, true, false, false, true, true));
        byte[] joystickData = session.ReadMemory(0xDFF00C, 2);
        Assert.Equal(0x01, joystickData[0]);
        Assert.Equal(0x03, joystickData[1]);
        Assert.True(joystick.SetJoystick(2, false, false, false, false, false));
        joystickData = session.ReadMemory(0xDFF00C, 2);
        Assert.Equal(0x00, joystickData[0]);
        Assert.Equal(0x00, joystickData[1]);
        Assert.True(viewModel.Serial.IsSerialAvailable);
        Assert.Same(viewModel.Serial, ((IEmulatorSerialHost)viewModel).SerialController);
        Assert.Equal("amiga", controller.MachineId);
        Assert.Equal(ProfileIds, session.Profiles.Select(profile => profile.Id));

        AmigaEmulatorSession missingRomSession = new(new StubLocalization(), () => null);
        Assert.False(missingRomSession.HasRom);
        Assert.False(missingRomSession.StepFrame());
        Assert.Equal(0, missingRomSession.TotalCycles);
        byte[] save = missingRomSession.SaveState();
        missingRomSession.Reset(); missingRomSession.LoadState(save);
        Assert.Equal("a500-pal-512k", missingRomSession.SelectedProfileId);
    }

    [Fact]
    public void DebuggerReadsHighRomAndUsesTheFullProgramCounter()
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"amiga-{Guid.NewGuid():N}.rom");
        byte[] rom = new byte[256 * 1024];
        byte[] resetVectors = [0x00, 0x07, 0xFF, 0xFC, 0x00, 0xFC, 0x00, 0x08];
        resetVectors.CopyTo(rom, 0);
        rom[8] = 0x4E; rom[9] = 0x71; // NOP
        rom[10] = 0x60; rom[11] = 0xFE; // BRA to itself
        File.WriteAllBytes(romPath, rom);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => romPath);
            using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
            Assert.True(viewModel.HasDebugger);
            Assert.Equal(0x00FF_FFFFu, viewModel.MaximumDebugAddress);
            Assert.Contains("PC", viewModel.ReadRegisters().Select(register => register.Name));

            Assert.Equal(0xFF_FFFFu, session.MaximumDebugAddress);
            Assert.Equal(resetVectors[..4], session.ReadMemory(0xFC_0000, 4));
            Assert.Equal(2, session.ReadMemory(0xDF_F000, 2).Length);
            Assert.StartsWith("> $FC0008", session.DisassembleAt(0xFC_0008, 1), StringComparison.Ordinal);
            Assert.True(session.ToggleBreakpoint(0xFC_000A));
            Assert.Equal([0xFC_000Au], session.GetBreakpoints());
            _ = session.StepFrame();
            Assert.True(session.BreakpointHit);
        }
        finally
        {
            File.Delete(romPath);
        }
    }

    [Fact]
    public void RuntimeControlsStartPauseResumeAndPowerOff()
    {
        string romPath = WriteTestKickstart();
        try
        {
            StubLocalization localization = new();
            using AmigaEmulatorSession session = new(localization, () => romPath);
            using AmigaViewModel viewModel = new(session, new StubSettings(), localization);

            Assert.True(viewModel.Start());
            Assert.True(viewModel.IsRunning);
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
        finally
        {
            File.Delete(romPath);
        }
    }

    [Fact]
    public void DisplayOptionsExposeSharedScanlinesAndCrtColorControls()
    {
        StubLocalization localization = new();
        using AmigaEmulatorSession session = new(localization, () => null);
        using AmigaViewModel viewModel = new(session, new StubSettings(), localization);
        IEmulatorDisplayOptions display = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(viewModel);

        display.ShowScanlines = true;
        display.ScalingMode = MonitorScalingMode.Fit;
        display.CrtStrength = 55;
        display.ColorBleed = 30;
        display.Saturation = 85;
        display.CrtCurvature = 25;
        display.CrtGlow = 15;

        Assert.True(display.ShowScanlines);
        Assert.Equal(MonitorScalingMode.Fit, display.ScalingMode);
        Assert.Equal((55, 30, 85, 25, 15), (display.CrtStrength, display.ColorBleed, display.Saturation, display.CrtCurvature, display.CrtGlow));
    }

    private static string WriteTestKickstart()
    {
        string path = Path.Combine(Path.GetTempPath(), $"amiga-runtime-{Guid.NewGuid():N}.rom");
        byte[] rom = new byte[256 * 1024];
        byte[] vectors = [0x00, 0x07, 0xFF, 0xFC, 0x00, 0xFC, 0x00, 0x08];
        vectors.CopyTo(rom, 0);
        rom[8] = 0x4E; rom[9] = 0x71;
        rom[10] = 0x60; rom[11] = 0xFE;
        File.WriteAllBytes(path, rom);
        return path;
    }

    [Fact]
    public void SessionFrameIs640By512AndRejectsTheOldSize()
    {
        AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        Assert.Equal(640, session.FrameWidth);
        Assert.Equal(512, session.FrameHeight);
        long version = -1;
        Assert.Throws<ArgumentException>(() => session.TryRender(ref version, new uint[640 * 256]));
        Assert.True(session.TryRender(ref version, new uint[640 * 512]));
    }

    [Fact]
    public void HostMouseAndButtonsReachThePort1Mouse()
    {
        string romPath = CreateLoopingRom();
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => romPath);
            using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());

            viewModel.HostMouseMove(2.5, 1.5); // one count per frame pixel: X 2, Y 1, both halves are kept
            viewModel.HostMouseMove(0.5, 0);   // the kept half of X completes a count: X 3
            viewModel.HostMouseButtons(true, true);
            Assert.Equal(0, MouseCounter(session)); // movement waits for the next emulated frame

            _ = session.StepFrame();
            using JsonDocument state = JsonDocument.Parse(session.SaveState());
            JsonElement bus = state.RootElement.GetProperty("Machine").GetProperty("Bus");
            Assert.Equal((1 << 8) | 3, bus.GetProperty("Custom").GetProperty("Mouse").GetInt32()); // X 3, Y 1
            Assert.Equal(0xBF, bus.GetProperty("CiaA").GetProperty("InputA").GetInt32());

            viewModel.HostMouseMove(0, 0.5); // the kept half of Y completes a count: Y 2
            _ = session.StepFrame();
            Assert.Equal((2 << 8) | 3, MouseCounter(session));
        }
        finally { File.Delete(romPath); }
    }

    [Theory]
    [InlineData(300, 127, 254, 44)]
    [InlineData(-300, 129, 2, 212)]
    public void LargeHostMouseMotionIsDrainedInSignedSevenBitChunksPerFrame(int motion, int first, int second, int third)
    {
        string romPath = CreateLoopingRom();
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => romPath);
            using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
            viewModel.HostMouseMove(motion, 0);

            Assert.Equal(0, MouseCounter(session));
            _ = session.StepFrame();
            Assert.Equal(first, MouseCounter(session));
            _ = session.StepFrame();
            Assert.Equal(second, MouseCounter(session));
            _ = session.StepFrame();
            Assert.Equal(third, MouseCounter(session));
        }
        finally { File.Delete(romPath); }
    }

    [Fact]
    public void QueuedHostMouseMotionSurvivesSaveAndLoad()
    {
        string romPath = CreateLoopingRom();
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => romPath);
            using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
            viewModel.HostMouseMove(300, -300);

            byte[] state = session.SaveState();
            session.LoadState(state);

            Assert.Equal(0, MouseCounter(session));
            _ = session.StepFrame();
            Assert.Equal((0x81 << 8) | 0x7F, MouseCounter(session));
            _ = session.StepFrame();
            Assert.Equal((0x02 << 8) | 0xFE, MouseCounter(session));
            _ = session.StepFrame();
            Assert.Equal((0xD4 << 8) | 0x2C, MouseCounter(session));
        }
        finally { File.Delete(romPath); }
    }

    [Fact]
    public void SaveStateWithoutQueuedMouseFieldsRemainsCompatible()
    {
        using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        JsonNode state = JsonNode.Parse(session.SaveState())!;
        state.AsObject().Remove(nameof(AmigaSaveState.QueuedMouseX));
        state.AsObject().Remove(nameof(AmigaSaveState.QueuedMouseY));

        session.LoadState(Encoding.UTF8.GetBytes(state.ToJsonString()));

        Assert.Equal("a500-pal-512k", session.SelectedProfileId);
    }

    private static int MouseCounter(AmigaEmulatorSession session)
    {
        using JsonDocument state = JsonDocument.Parse(session.SaveState());
        return state.RootElement.GetProperty("Machine").GetProperty("Bus").GetProperty("Custom").GetProperty("Mouse").GetInt32();
    }

    private static string CreateLoopingRom()
    {
        string path = Path.Combine(Path.GetTempPath(), $"amiga-{Guid.NewGuid():N}.rom");
        byte[] rom = new byte[256 * 1024];
        byte[] vectors = [0x00, 0x07, 0xFF, 0xFC, 0x00, 0xFC, 0x00, 0x08];
        vectors.CopyTo(rom, 0);
        rom[8] = 0x4E; rom[9] = 0x71;
        rom[10] = 0x60; rom[11] = 0xFE;
        File.WriteAllBytes(path, rom);
        return path;
    }

    [Fact]
    public void HostPointerHidesOnlyOnceTheGuestPointerIsDrawn()
    {
        AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
        Assert.False(viewModel.HostMouseHidesCursor);

        JsonNode state = JsonNode.Parse(session.SaveState())!;
        state["Machine"]!["Denise"]!["Sprites"]!["Armed"]![0] = true; // the Workbench pointer is sprite 0
        session.LoadState(Encoding.UTF8.GetBytes(state.ToJsonString()));
        Assert.True(viewModel.HostMouseHidesCursor);
    }

    [Theory]
    [InlineData(Key.A, 0x20)]
    [InlineData(Key.Q, 0x10)]
    [InlineData(Key.M, 0x37)]
    [InlineData(Key.D0, 0x0A)]
    [InlineData(Key.F10, 0x59)]
    [InlineData(Key.Escape, 0x45)]
    [InlineData(Key.PageUp, 0x66)]
    [InlineData(Key.F11, null)]
    public void HostKeysMapToRawCodes(Key key, int? code) => Assert.Equal(code, (int?)AmigaKeyMap.RawCode(key));

    [Theory]
    [InlineData('1', 0x01, false)]
    [InlineData('!', 0x01, true)]
    [InlineData('z', 0x31, false)]
    [InlineData('Z', 0x31, true)]
    [InlineData('/', 0x3A, false)]
    [InlineData('\r', 0x44, false)]
    public void CharactersMapToKeys(char character, int code, bool shift)
    {
        Assert.True(AmigaKeyMap.TryGetCharacter(character, out byte actual, out bool actualShift));
        Assert.Equal((code, shift), ((int)actual, actualShift));
    }

    [Fact]
    public void TextIsRefusedWholeWhenItCannotBeTyped()
    {
        string rom = Path.Combine(Path.GetTempPath(), $"amiga-{Guid.NewGuid():N}.rom");
        File.WriteAllBytes(rom, new byte[256 * 1024]);
        try
        {
            AmigaEmulatorSession session = new(new StubLocalization(), () => rom);
            Assert.True(session.TypeText("Ab 1\r"));
            Assert.False(session.TypeText("aą"));        // no key for it
            Assert.False(session.TypeText(new string('a', 200))); // longer than the keyboard can hold
        }
        finally
        {
            File.Delete(rom);
        }
    }

    [Fact]
    public void FloppyInsertRefusesWrongFilesAndWriteProtectsFromTheAttribute()
    {
        string adf = WriteFile(0x11), wrongSize = WriteFile(0x11, AmigaFloppy.ImageBytes - 1), notAdf = WriteFile(0x11, extension: ".st");
        string readOnly = WriteFile(0x11, readOnly: true);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.False(session.InsertDisk(wrongSize, 0));
            Assert.NotNull(session.LastError);
            Assert.False(session.InsertDisk(notAdf, 0));
            Assert.Null(session.DiskPath(0));
            Assert.True(session.InsertDisk(adf, 0));
            Assert.Equal(Path.GetFullPath(adf), session.MountedDiskPath);
            Assert.False(session.Floppy.IsWriteProtected(0));
            Assert.False(session.InsertDisk(readOnly, 1)); // DF1 not connected by default
            Assert.True(session.SetExternalFloppyDriveCount(1));
            Assert.True(session.InsertDisk(readOnly, 1));
            Assert.True(session.Floppy.IsWriteProtected(1));
            Assert.False(session.InsertDisk(adf, 4));  // only DF0..DF3 exist
            Assert.True(session.EjectDisk(0));
            Assert.Null(session.DiskPath(0));
        }
        finally { Delete(adf, wrongSize, notAdf, readOnly); }
    }

    [Fact]
    public void UnsavedWritesReachTheFileOnlyOnSaveOrEject()
    {
        string adf = WriteFile(0x11);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(adf, 0));
            Assert.True(session.SaveDisk(0)); // nothing unsaved: the file is not touched
            MakeDirty(session, 0, 0x5A);
            Assert.True(session.DiskDrives[0].UnsavedChanges);
            Assert.Equal(0x11, File.ReadAllBytes(adf)[0]);
            Assert.True(session.SaveDisk(0));
            Assert.False(session.DiskDrives[0].UnsavedChanges);
            Assert.Equal(0x5A, File.ReadAllBytes(adf)[0]);
            MakeDirty(session, 0, 0x6B);
            Assert.True(session.EjectDisk(0));
            Assert.Equal(0x6B, File.ReadAllBytes(adf)[0]);
            Assert.Null(session.DiskPath(0));
        }
        finally { Delete(adf); }
    }

    [Fact]
    public void ChangedOutsideFileIsKeptAndTheWritesGoToAConflictFile()
    {
        string adf = WriteFile(0x11);
        string folder = Path.GetDirectoryName(adf)!, name = Path.GetFileNameWithoutExtension(adf);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(adf, 0));
            MakeDirty(session, 0, 0x5A);
            File.WriteAllBytes(adf, Filled(0x22)); // changed by someone else meanwhile
            Assert.True(session.SaveDisk(0));
            Assert.Equal(0x22, File.ReadAllBytes(adf)[0]);
            string[] conflicts = Directory.GetFiles(folder, $"{name}.conflict-*");
            try
            {
                Assert.Single(conflicts);
                Assert.Equal(0x5A, File.ReadAllBytes(conflicts[0])[0]);
                Assert.Equal(conflicts[0], session.DiskPath(0)); // the drive keeps using the path it wrote
            }
            finally { Delete(conflicts); }
        }
        finally { Delete(adf); }
    }

    [Fact]
    public void OneWritableDiskIsInOneDriveOnlyAcrossMachines()
    {
        string adf = WriteFile(0x11);
        try
        {
            using AmigaEmulatorSession first = new(new StubLocalization(), () => null);
            using AmigaEmulatorSession second = new(new StubLocalization(), () => null);
            Assert.True(first.SetExternalFloppyDriveCount(1));
            Assert.True(first.InsertDisk(adf, 0));
            Assert.False(second.InsertDisk(adf, 0));
            Assert.Equal(MediaInUseException.MessageKey, second.LastError);
            Assert.False(first.InsertDisk(adf, 1)); // the same machine, the other drive
            Assert.True(first.EjectDisk(0));
            Assert.True(second.InsertDisk(adf, 0));
        }
        finally { Delete(adf); }
    }

    [Fact]
    public void DisksSurviveResetPowerCycleAndProfileChangeWithTheirUnsavedWrites()
    {
        string adf = WriteFile(0x11), other = WriteFile(0x33);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.SetExternalFloppyDriveCount(1));
            Assert.True(session.InsertDisk(adf, 0));
            Assert.True(session.InsertDisk(other, 1));
            MakeDirty(session, 0, 0x5A);

            session.Reset();
            session.PowerCycle();
            Assert.True(session.SelectProfile("a500-pal-1m"));
            Assert.Equal(Path.GetFullPath(adf), session.DiskPath(0));
            Assert.Equal(Path.GetFullPath(other), session.DiskPath(1));
            Assert.True(session.Floppy.HasDisk(1));
            Assert.True(session.DiskDrives[0].UnsavedChanges);

            Assert.True(session.EjectDisk(0));
            Assert.Equal(0x5A, File.ReadAllBytes(adf)[0]);
        }
        finally { Delete(adf, other); }
    }

    [Fact]
    public void StateLoadPutsTheSavedDiskBackAndTheGuestSeesADiskChange()
    {
        string first = WriteFile(0x11), second = WriteFile(0x22);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(first, 0));
            session.Floppy.SetDriveControl(0xF6); // select DF0 and step once: the disk has been seen
            session.Floppy.SetDriveControl(0xF7);
            byte[] save = session.SaveState();

            Assert.True(session.EjectDisk(0));
            Assert.True(session.InsertDisk(second, 0));
            session.LoadState(save);
            Assert.Equal(Path.GetFullPath(first), session.DiskPath(0));
            Assert.Equal(0x11, session.Floppy.Image(0)![0]);
            session.Floppy.SetDriveControl(0xF6);
            Assert.Equal(0, session.Floppy.CiaAPins & 0x04); // /CHNG low: another disk than the guest had

            session.LoadState(save); // the same disk again: no change for the guest
            session.Floppy.SetDriveControl(0xF6);
            Assert.NotEqual(0, session.Floppy.CiaAPins & 0x04);
        }
        finally { Delete(first, second); }
    }

    [Fact]
    public void FileChangedOutsideBeforeTheSaveIsNotOverwrittenByALoad()
    {
        string adf = WriteFile(0x11);
        string folder = Path.GetDirectoryName(adf)!, name = Path.GetFileNameWithoutExtension(adf);
        string[] conflicts = [];
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(adf, 0));
            File.WriteAllBytes(adf, Filled(0x22)); // changed outside, then the state is taken
            byte[] state = session.SaveState();
            session.LoadState(state);
            Assert.True(session.EjectDisk(0));

            Assert.Equal(0x22, File.ReadAllBytes(adf)[0]);
            conflicts = Directory.GetFiles(folder, $"{name}.conflict-*");
            Assert.Single(conflicts);
            Assert.Equal(0x11, File.ReadAllBytes(conflicts[0])[0]);
        }
        finally { Delete(adf); Delete(conflicts); }
    }

    [Fact]
    public void QuickLoadingTheSameStateTwiceWritesNoConflictFile()
    {
        string adf = WriteFile(0x11);
        string folder = Path.GetDirectoryName(adf)!, name = Path.GetFileNameWithoutExtension(adf);
        string[] conflicts = [];
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(adf, 0));
            session.LoadState(Dirtied(session.SaveState(), 0, 0x5A)); // a guest write, not saved yet
            byte[] quick = session.SaveState();
            session.LoadState(quick);
            session.LoadState(quick);
            Assert.True(session.EjectDisk(0));

            Assert.Equal(0x5A, File.ReadAllBytes(adf)[0]);
            conflicts = Directory.GetFiles(folder, $"{name}.conflict-*");
            Assert.Empty(conflicts);
        }
        finally { Delete(adf); Delete(conflicts); }
    }

    [Fact]
    public void QuickLoadAfterMoreWritesEndsWithTheStateImageAndNoConflictFile()
    {
        string adf = WriteFile(0x11);
        string folder = Path.GetDirectoryName(adf)!, name = Path.GetFileNameWithoutExtension(adf);
        string[] conflicts = [];
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(adf, 0));
            byte[] quick = session.SaveState();
            session.LoadState(Dirtied(session.SaveState(), 0, 0x6B)); // the guest writes more
            session.LoadState(quick);
            Assert.True(session.EjectDisk(0));

            Assert.Equal(Filled(0x11), File.ReadAllBytes(adf));
            conflicts = Directory.GetFiles(folder, $"{name}.conflict-*");
            Assert.Empty(conflicts);
        }
        finally { Delete(adf); Delete(conflicts); }
    }

    [Fact]
    public void RepeatedLoadsOfAnUntrustedStateWriteOneConflictFileOnEject()
    {
        string adf = WriteFile(0x11);
        string folder = Path.GetDirectoryName(adf)!, name = Path.GetFileNameWithoutExtension(adf);
        string[] conflicts = [];
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(adf, 0));
            byte[] quick = session.SaveState();
            session.LoadState(Dirtied(session.SaveState(), 0, 0x6B)); // the guest writes
            Assert.True(session.EjectDisk(0));                      // the write reaches the file
            Assert.True(session.InsertDisk(adf, 0));                // a new insertion of the file, which the state does not vouch for
            session.LoadState(quick);
            session.LoadState(quick);
            Assert.Empty(Directory.GetFiles(folder, $"{name}.conflict-*"));

            Assert.True(session.EjectDisk(0));
            conflicts = Directory.GetFiles(folder, $"{name}.conflict-*");
            Assert.Single(conflicts);
            Assert.Equal(0x11, File.ReadAllBytes(conflicts[0])[0]);
            Assert.Equal(0x6B, File.ReadAllBytes(adf)[0]);
        }
        finally { Delete(adf); Delete(conflicts); }
    }

    [Fact]
    public void EjectOutsideEditReinsertThenLoadKeepsTheOutsideChange()
    {
        string adf = WriteFile(0x11);
        string folder = Path.GetDirectoryName(adf)!, name = Path.GetFileNameWithoutExtension(adf);
        string[] conflicts = [];
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(adf, 0));
            byte[] state = session.SaveState();
            Assert.True(session.EjectDisk(0));
            File.WriteAllBytes(adf, Filled(0x22));
            Assert.True(session.InsertDisk(adf, 0)); // a new insertion of the changed file
            session.LoadState(state);
            Assert.True(session.EjectDisk(0));

            Assert.Equal(0x22, File.ReadAllBytes(adf)[0]);
            conflicts = Directory.GetFiles(folder, $"{name}.conflict-*");
            Assert.Single(conflicts);
            Assert.Equal(0x11, File.ReadAllBytes(conflicts[0])[0]);
        }
        finally { Delete(adf); Delete(conflicts); }
    }

    private static string WriteFile(byte fill, int length = AmigaFloppy.ImageBytes, bool readOnly = false, string extension = ".adf")
    {
        string path = Path.Combine(Path.GetTempPath(), $"amiga-{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, Filled(fill, length));
        if (readOnly) File.SetAttributes(path, FileAttributes.ReadOnly);
        return path;
    }

    private static byte[] Filled(byte fill, int length = AmigaFloppy.ImageBytes)
    {
        byte[] bytes = new byte[length];
        Array.Fill(bytes, fill);
        return bytes;
    }

    // The guest's writes are not simulated here: a disk becomes dirty through a state that carries its unsaved writes.
    private static byte[] Dirtied(byte[] saved, int drive, byte value)
    {
        AmigaSaveState state = JsonSerializer.Deserialize<AmigaSaveState>(saved)!;
        AmigaDiskSave disk = (drive == 0 ? state.Df0 : state.Df1)!;
        byte[] contents = (byte[])disk.Contents.Clone();
        contents[0] = value;
        AmigaDiskSave edited = disk with { Dirty = true, Contents = contents };
        return JsonSerializer.SerializeToUtf8Bytes(drive == 0 ? state with { Df0 = edited } : state with { Df1 = edited });
    }

    private static void MakeDirty(AmigaEmulatorSession session, int drive, byte value) => session.LoadState(Dirtied(session.SaveState(), drive, value));

    [Fact]
    public void ReinsertingTheSameFileWritesItsUnsavedWritesFirst()
    {
        string adf = WriteFile(0x11);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(adf, 0));
            MakeDirty(session, 0, 0x5A);
            Assert.True(session.InsertDisk(adf, 0));
            Assert.Equal(0x5A, File.ReadAllBytes(adf)[0]);
            Assert.Equal(0x5A, session.Floppy.Image(0)![0]);
            Assert.False(session.DiskDrives[0].UnsavedChanges);
        }
        finally { Delete(adf); }
    }

    [Fact]
    public void FailedInsertLeavesTheOldDiskIn()
    {
        string adf = WriteFile(0x11), wrongSize = WriteFile(0x11, AmigaFloppy.ImageBytes - 1);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(adf, 0));
            Assert.False(session.InsertDisk(wrongSize, 0));
            Assert.Equal(Path.GetFullPath(adf), session.DiskPath(0));
            Assert.True(session.Floppy.HasDisk(0));
        }
        finally { Delete(adf, wrongSize); }
    }

    [Fact]
    public void StateLoadThatFailsPartwayKeepsTheOpenDiskAndItsWrites()
    {
        string adf = WriteFile(0x11), disk = WriteFile(0x33);
        try
        {
            byte[] state;
            using (AmigaEmulatorSession saver = new(new StubLocalization(), () => null))
            {
                Assert.True(saver.SetExternalFloppyDriveCount(1));
                Assert.True(saver.InsertDisk(adf, 0));
                Assert.True(saver.InsertDisk(disk, 1));
                state = saver.SaveState();
            }

            using AmigaEmulatorSession holder = new(new StubLocalization(), () => null);
            Assert.True(holder.InsertDisk(disk, 0)); // the state's second disk is in use elsewhere now
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(adf, 0));
            MakeDirty(session, 0, 0x5A);

            Assert.Throws<InvalidDataException>(() => session.LoadState(state));
            Assert.Equal(Path.GetFullPath(adf), session.DiskPath(0));
            Assert.True(session.DiskDrives[0].UnsavedChanges);
            Assert.True(session.EjectDisk(0));
            Assert.Equal(0x5A, File.ReadAllBytes(adf)[0]); // the open disk got its writes, not the state's file
            Assert.Equal(0x33, File.ReadAllBytes(disk)[0]);
        }
        finally { Delete(adf, disk); }
    }

    [Fact]
    public void ExternalChangeThenStateLoadWritesToAConflictFile()
    {
        string adf = WriteFile(0x11);
        string folder = Path.GetDirectoryName(adf)!, name = Path.GetFileNameWithoutExtension(adf);
        string[] conflicts = [];
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.InsertDisk(adf, 0));
            byte[] state = Dirtied(session.SaveState(), 0, 0x5A); // saved with the original bytes
            File.WriteAllBytes(adf, Filled(0x22));                  // then changed outside the emulator
            session.LoadState(state);
            Assert.True(session.EjectDisk(0));

            Assert.Equal(0x22, File.ReadAllBytes(adf)[0]);
            conflicts = Directory.GetFiles(folder, $"{name}.conflict-*");
            Assert.Single(conflicts);
            Assert.Equal(0x5A, File.ReadAllBytes(conflicts[0])[0]);
        }
        finally { Delete(adf); Delete(conflicts); }
    }

    [Fact]
    public void DisksSwappedBetweenDrivesStillLoad()
    {
        string first = WriteFile(0x11), second = WriteFile(0x22);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.SetExternalFloppyDriveCount(1));
            Assert.True(session.InsertDisk(first, 0));
            Assert.True(session.InsertDisk(second, 1));
            byte[] state = session.SaveState();
            Assert.True(session.EjectDisk(0));
            Assert.True(session.EjectDisk(1));
            Assert.True(session.InsertDisk(second, 0));
            Assert.True(session.InsertDisk(first, 1));

            session.LoadState(state);
            Assert.Equal(Path.GetFullPath(first), session.DiskPath(0));
            Assert.Equal(Path.GetFullPath(second), session.DiskPath(1));
        }
        finally { Delete(first, second); }
    }

    [Fact]
    public void WriteFailureOnCloseKeepsTheOtherDriveAndDoesNotThrow()
    {
        string first = WriteFile(0x11), second = WriteFile(0x22);
        string[] conflicts = [];
        try
        {
            AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.SetExternalFloppyDriveCount(1));
            Assert.True(session.InsertDisk(first, 0));
            Assert.True(session.InsertDisk(second, 1));
            session.LoadState(Dirtied(Dirtied(session.SaveState(), 0, 0x5A), 1, 0x6B));
            File.SetAttributes(first, FileAttributes.ReadOnly); // the write of DF0 on close is refused

            session.Dispose();

            Assert.Equal(0x6B, File.ReadAllBytes(second)[0]);
            conflicts = Directory.GetFiles(Path.GetDirectoryName(first)!, $"{Path.GetFileNameWithoutExtension(first)}.conflict-*");
            Assert.Single(conflicts);
            Assert.Equal(0x5A, File.ReadAllBytes(conflicts[0])[0]);
            Assert.Equal(0x11, File.ReadAllBytes(first)[0]);
        }
        finally { Delete(first, second); Delete(conflicts); }
    }

    [Fact]
    public void StateLoadRefreshesTheDiskLabelsAndAFailedQuickLoadIsReported()
    {
        string adf = WriteFile(0x11), other = WriteFile(0x22);
        string stateFile = Path.Combine(Path.GetTempPath(), $"amiga-{Guid.NewGuid():N}.amigastate");
        try
        {
            using (AmigaEmulatorSession saver = new(new StubLocalization(), () => null))
            {
                Assert.True(saver.InsertDisk(adf, 0));
                File.WriteAllBytes(stateFile, saver.SaveState());
            }

            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
            Assert.True(viewModel.InsertDisk(other, 0));
            List<string> changed = [];
            viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? string.Empty);

            Assert.True(viewModel.LoadStateFromFile(stateFile));
            Assert.Contains(nameof(AmigaViewModel.Df0Label), changed);
            Assert.Equal(Path.GetFullPath(adf), viewModel.DiskDrives[0].Path);

            Assert.True(viewModel.QuickSaveState());
            Assert.True(viewModel.EjectDisk(0));
            using AmigaEmulatorSession holder = new(new StubLocalization(), () => null);
            Assert.True(holder.SetExternalFloppyDriveCount(1));
            Assert.True(holder.InsertDisk(adf, 1)); // the quick state's disk is in use elsewhere now
            Assert.False(viewModel.QuickLoadState());
            Assert.False(string.IsNullOrEmpty(viewModel.StatusMessage));
        }
        finally { Delete(adf, other, stateFile); }
    }

    [Fact]
    public void CrtPresetAppliesClassicColorCrtSettingsAndResetClearsThem()
    {
        using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());

        viewModel.ApplyCrtPresetCommand.Execute(null);

        Assert.Equal(MonitorPhosphorMode.Color, viewModel.PhosphorMode);
        Assert.True(viewModel.EnableFrameBlending);
        Assert.True(viewModel.ShowScanlines);
        Assert.Equal(35, viewModel.CrtStrength);
        Assert.Equal(40, viewModel.ColorBleed);
        Assert.Equal(30, viewModel.PhosphorDecay);
        Assert.Equal(15, viewModel.CrtCurvature);
        Assert.Equal(20, viewModel.CrtGlow);

        viewModel.ResetDisplayOptionsCommand.Execute(null);
        Assert.Equal(0, viewModel.CrtStrength);
        Assert.Equal(0, viewModel.ColorBleed);
        Assert.Equal(0, viewModel.PhosphorDecay);
    }

    [Fact]
    public void DmsAndExtendedAdfMountReadOnlyAndSurviveSaveState()
    {
        string dmsPath = Path.Combine(Path.GetTempPath(), $"amiga-{Guid.NewGuid():N}.dms");
        string extPath = Path.Combine(Path.GetTempPath(), $"amiga-{Guid.NewGuid():N}.adf");
        string badDmsPath = Path.Combine(Path.GetTempPath(), $"amiga-bad-{Guid.NewGuid():N}.dms");
        try
        {
            byte[] cyl0 = new byte[AmigaDmsDecoder.CylinderBytes];
            cyl0[0] = 0x44; cyl0[1] = 0x4F; cyl0[2] = 0x53; // "DOS"
            File.WriteAllBytes(dmsPath, BuildStoreDms(cyl0));
            File.WriteAllBytes(extPath, BuildExtendedUae1Adf());
            File.WriteAllBytes(badDmsPath, new byte[AmigaDmsDecoder.FileHeaderBytes]); // missing "DMS!" magic

            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            Assert.True(session.SetExternalFloppyDriveCount(1));
            Assert.False(session.InsertDisk(badDmsPath, 0));
            Assert.NotNull(session.LastError);

            Assert.True(session.InsertDisk(dmsPath, 0));
            Assert.True(session.Floppy.IsWriteProtected(0));
            Assert.Equal(0x44, session.Floppy.Image(0)![0]);

            Assert.True(session.InsertDisk(extPath, 1));
            Assert.True(session.Floppy.IsExtendedImage(1));
            Assert.True(session.Floppy.IsWriteProtected(1));

            byte[] saved = session.SaveState();
            Assert.True(session.EjectDisk(0));
            Assert.True(session.EjectDisk(1));
            session.LoadState(saved);

            Assert.Equal(Path.GetFullPath(dmsPath), session.DiskPath(0));
            Assert.Equal(Path.GetFullPath(extPath), session.DiskPath(1));
            Assert.True(session.Floppy.IsExtendedImage(1));
            Assert.Equal(0x44, session.Floppy.Image(0)![0]);
        }
        finally { Delete(dmsPath, extPath, badDmsPath); }
    }

    private static byte[] BuildStoreDms(byte[] cyl0)
    {
        byte[] fileHdr = new byte[AmigaDmsDecoder.FileHeaderBytes];
        "DMS!"u8.CopyTo(fileHdr);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(fileHdr.AsSpan(18, 2), 79);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(fileHdr.AsSpan(42, 2), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(fileHdr.AsSpan(54, 2), AmigaDmsDecoder.Crc16(fileHdr.AsSpan(4, 50)));

        byte[] trkHdr = new byte[AmigaDmsDecoder.TrackHeaderBytes];
        trkHdr[0] = (byte)'T'; trkHdr[1] = (byte)'R';
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(6, 2), (ushort)cyl0.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(8, 2), (ushort)cyl0.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(10, 2), (ushort)cyl0.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(14, 2), AmigaDmsDecoder.Checksum16(cyl0));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(16, 2), AmigaDmsDecoder.Crc16(cyl0));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(trkHdr.AsSpan(18, 2), AmigaDmsDecoder.Crc16(trkHdr.AsSpan(0, 18)));

        byte[] result = new byte[fileHdr.Length + trkHdr.Length + cyl0.Length];
        fileHdr.CopyTo(result, 0);
        trkHdr.CopyTo(result, fileHdr.Length);
        cyl0.CopyTo(result, fileHdr.Length + trkHdr.Length);
        return result;
    }

    private static byte[] BuildExtendedUae1Adf()
    {
        byte[] raw = new byte[12800];
        Array.Fill(raw, (byte)0xAA);
        byte[] result = new byte[12 + 160 * 12 + raw.Length];
        "UAE-1ADF"u8.CopyTo(result);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(10, 2), 160);
        int t0 = 12;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(t0 + 2, 2), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(t0 + 4, 4), (uint)raw.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(t0 + 8, 4), (uint)(raw.Length * 8));
        raw.CopyTo(result, 12 + 160 * 12);
        return result;
    }

    private static void Delete(params string[] paths)
    {
        foreach (string path in paths)
        {
            if (!File.Exists(path)) continue;
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
    }

    [Fact]
    public void SelectingA1200ProfileConfiguresAgaMemoryClockIdeAndRegisters()
    {
        using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        Assert.True(session.SelectProfile("a1200-pal-2m"));

        Assert.Equal("a1200-pal-2m", session.SelectedProfileId);
        Assert.Equal(2048, session.ChipRamKiB);
        Assert.True(session.IsHdfSupported);
        Assert.Equal(14_187_580, session.ClockHz);
        Assert.Equal(AmigaChipset.Aga, session.CurrentProfile.Chipset);
        Assert.Equal(2, session.CurrentProfile.ClockMultiplier);
        Assert.Equal(AmigaProfile.FrameCycles * 2, session.CurrentProfile.ProfileFrameCycles);
        Assert.Equal("Motorola 68EC020 + AGA custom chips", session.CpuArchitecture);
        Assert.InRange(1.0 / ((double)session.CurrentProfile.ProfileFrameCycles / session.ClockHz), 50.0, 50.2);
        Assert.Equal(A1200TrapdoorModules, Enum.GetValues<AmigaTrapdoorModule>().Where(session.CurrentProfile.IsTrapdoorModuleAllowed));

        IReadOnlyList<CpuRegisterSnapshot> regs = session.ReadRegisters();
        Assert.Contains(regs, r => r.Name == "VBR" && r.BitWidth == 32);
        Assert.Contains(regs, r => r.Name == "CACR" && r.BitWidth == 32);

        double expectedPeriod = (double)session.CurrentProfile.ProfileFrameCycles / session.ClockHz;
        Assert.InRange(expectedPeriod, 0.01996, 0.01998);
    }

    [Fact]
    public void A1200ViewModelExposesTrapdoorAndPcmciaOptionsAndPersistsInSaveState()
    {
        StubLocalization localization = new();
        using AmigaEmulatorSession session = new(localization, () => null);
        using AmigaViewModel viewModel = new(session, new StubSettings(), localization);

        Assert.False(viewModel.IsPcmciaSupported);
        Assert.True(viewModel.IsSideFastRamVisible);

        Assert.True(session.SelectProfile("a1200-pal-2m"));
        viewModel.SelectedTrapdoorModule = AmigaTrapdoorModule.None;
        Assert.True(viewModel.IsPcmciaSupported);
        Assert.False(viewModel.IsSideFastRamVisible);
        Assert.Equal(A1200TrapdoorModules, viewModel.TrapdoorOptions);
        Assert.Equal(A1200PcmciaOptions, viewModel.PcmciaOptions);

        viewModel.SelectedTrapdoorModule = AmigaTrapdoorModule.Fast4MWithRtc;
        viewModel.SelectedPcmciaCard = AmigaPcmciaCard.Sram2M;
        Assert.Equal(4096, session.FastRamKiB);
        Assert.Equal(2048, session.PcmciaRamKiB);
        Assert.False(viewModel.IsPcmciaDisabledByFastRam);
        Assert.Equal("Amiga_PcmciaSramReady", viewModel.PcmciaStatus);
        Assert.Equal("Amiga_MemorySummaryWithPcmcia", viewModel.MemorySummary);

        // Write sentinel byte into PCMCIA SRAM at $600000 and persist state.
        AmigaMachine? machineBeforeSave = typeof(AmigaEmulatorSession)
            .GetField("_machine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(session) as AmigaMachine;
        Assert.NotNull(machineBeforeSave?.Bus.Pcmcia);
        machineBeforeSave.Bus.Pcmcia.WriteMemoryByte(AmigaPcmciaSlot.CommonMemoryStart, 0xA5);
        byte[] savedState = session.SaveState();

        // Fast8MWithRtc suppresses PCMCIA due to address overlap at $600000-$9FFFFF.
        viewModel.SelectedTrapdoorModule = AmigaTrapdoorModule.Fast8MWithRtc;
        Assert.Equal(8192, session.FastRamKiB);
        Assert.Equal(0, session.PcmciaRamKiB);
        Assert.True(viewModel.IsPcmciaDisabledByFastRam);
        Assert.Equal("Amiga_PcmciaDisabledByFastRam", viewModel.PcmciaStatus);

        // Loading saved state restores expansion config and SRAM bytes.
        session.LoadState(savedState);
        Assert.Equal("a1200-pal-2m", session.SelectedProfileId);
        Assert.Equal(AmigaTrapdoorModule.Fast4MWithRtc, session.TrapdoorModule);
        Assert.Equal(AmigaZorroFastRamSize.None, session.SideFastRam);
        Assert.Equal(AmigaPcmciaCard.Sram2M, session.PcmciaCard);
        Assert.Equal(4096, session.FastRamKiB);
        Assert.Equal(2048, session.PcmciaRamKiB);
        Assert.False(session.IsPcmciaDisabledByFastRam);
        Assert.Equal(0xA5, session.ReadMemory(AmigaPcmciaSlot.CommonMemoryStart, 1)[0]);

        // Switching back to A500 resets incompatible trapdoor and PCMCIA options cleanly.
        Assert.True(session.SelectProfile("a500-pal-512k"));
        Assert.Equal(AmigaTrapdoorModule.None, session.TrapdoorModule);
        Assert.Equal(AmigaPcmciaCard.None, session.PcmciaCard);
        Assert.False(session.IsPcmciaSupported);
        Assert.True(session.IsSideFastRamSupported);
        Assert.Equal(0, session.PcmciaRamKiB);
    }

    [Theory]
    [InlineData("a500-pal-512k")]
    [InlineData("a1200-pal-2m")]
    public void StepFrameSynchronizesToVBlankWithoutDrift(string profileId)
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"amiga-vblank-{Guid.NewGuid():N}.rom");
        byte[] rom = new byte[256 * 1024];
        // SSP = $0007FFFC, PC = $00FC0008; loop: NOP (4 cyc) + BRA.S loop (10 cyc) = 14 cyc/iter.
        byte[] resetVectors = [0x00, 0x07, 0xFF, 0xFC, 0x00, 0xFC, 0x00, 0x08];
        resetVectors.CopyTo(rom, 0);
        rom[8] = 0x4E; rom[9] = 0x71;   // NOP
        rom[10] = 0x60; rom[11] = 0xFC; // BRA.S -4 ($FC0008)
        File.WriteAllBytes(romPath, rom);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => romPath);
            Assert.True(session.SelectProfile(profileId));
            AmigaMachine machine = (AmigaMachine)typeof(AmigaEmulatorSession)
                .GetField("_machine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .GetValue(session)!;

            const int frames = 500;
            for (int frame = 1; frame <= frames; frame++)
            {
                Assert.False(session.StepFrame());
                Assert.Equal(frame, machine.Clock.TotalFrames);
                Assert.Equal(0, machine.Clock.Line);
                Assert.True(machine.Clock.LineCycleRemainder < AmigaProfile.CpuCyclesPerLine);
            }
        }
        finally
        {
            File.Delete(romPath);
        }
    }

    [Fact]
    public void SessionSupportsAllFourFloppyDrivesAndPersistsDf2Df3InSaveState()
    {
        string df2 = WriteFile(0x22), df3 = WriteFile(0x33);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());

            Assert.Equal(4, session.DiskDrives.Count);
            Assert.Equal(0, session.ExternalFloppyDriveCount);
            Assert.Equal(1, session.ConnectedFloppyDrives);
            Assert.False(viewModel.IsDf1Visible);
            Assert.False(viewModel.IsDf2Visible);
            Assert.False(viewModel.IsDf3Visible);
            Assert.False(viewModel.IsDf2Inserted);
            Assert.False(viewModel.IsDf3Inserted);

            viewModel.SelectedExternalFloppyDrives = 3;
            Assert.True(viewModel.IsDf1Visible);
            Assert.True(viewModel.IsDf2Visible);
            Assert.True(viewModel.IsDf3Visible);
            Assert.True(viewModel.InsertDisk(df2, 2));
            Assert.True(viewModel.InsertDisk(df3, 3));
            Assert.True(viewModel.IsDf2Inserted);
            Assert.True(viewModel.IsDf3Inserted);

            byte[] saved = session.SaveState();
            Assert.True(viewModel.EjectDisk(2));
            Assert.True(viewModel.EjectDisk(3));
            viewModel.SelectedExternalFloppyDrives = 0;
            Assert.False(viewModel.IsDf2Inserted);
            Assert.False(viewModel.IsDf3Inserted);

            session.LoadState(saved);
            Assert.Equal(3, session.ExternalFloppyDriveCount);
            Assert.Equal(4, session.ConnectedFloppyDrives);
            Assert.Equal(Path.GetFullPath(df2), session.DiskPath(2));
            Assert.Equal(Path.GetFullPath(df3), session.DiskPath(3));
        }
        finally { Delete(df2, df3); }
    }

    [Fact]
    public void ParallelDeviceAndVideoOutputModePersistAcrossRebuilds()
    {
        using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());

        Assert.Equal(AmigaParallelDevice.None, viewModel.SelectedParallelDevice);
        Assert.False(viewModel.IsPrinterSelected);
        Assert.Equal(AmigaVideoOutputMode.Rgb, viewModel.SelectedVideoOutputMode);

        viewModel.SelectedParallelDevice = AmigaParallelDevice.Printer;
        viewModel.SelectedVideoOutputMode = AmigaVideoOutputMode.Composite;
        Assert.True(viewModel.IsPrinterSelected);

        AmigaMachine machine = (AmigaMachine)typeof(AmigaEmulatorSession)
            .GetField("_machine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .GetValue(session)!;
        machine.Bus.ParallelPort.WriteDataByte((byte)'H');
        machine.Bus.ParallelPort.WriteDataByte((byte)'i');
        Assert.Equal("Hi", viewModel.PrinterOutput);
        Assert.Equal(2, session.PrinterByteCount);

        viewModel.ClearPrinterOutputCommand.Execute(null);
        Assert.Equal(string.Empty, viewModel.PrinterOutput);
        Assert.Equal(0, session.PrinterByteCount);

        session.PowerCycle();
        Assert.True(session.SelectProfile("a1200-pal-2m"));
        Assert.Equal(AmigaParallelDevice.Printer, session.ParallelDevice);
        Assert.Equal(AmigaVideoOutputMode.Composite, session.VideoOutputMode);
    }

    [Fact]
    public void RearPanelPortKeysResolveInEnglishAndPolishResources()
    {
        foreach (string file in new[] { "Strings.resx", "Strings.pl.resx" })
        {
            string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "src", "WpfApp4", "Resources", file));
            string xml = File.ReadAllText(path);
            foreach (AmigaProfile profile in AmigaProfile.All)
            {
                foreach (AmigaPortInfo port in profile.GetRearPanelPorts())
                {
                    Assert.Contains($"name=\"{port.LabelKey}\"", xml, StringComparison.Ordinal);
                    if (port.DetailKey is not null)
                        Assert.Contains($"name=\"{port.DetailKey}\"", xml, StringComparison.Ordinal);
                }
            }
        }
    }

    [Fact]
    public void ReducingExternalFloppyDrivesEjectsDetachedDrives()
    {
        string df0 = WriteFile(0x10), df1 = WriteFile(0x11), df2 = WriteFile(0x22), df3 = WriteFile(0x33);
        try
        {
            using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
            using AmigaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());

            Assert.Equal(0, session.ExternalFloppyDriveCount);
            Assert.Equal(1, session.ConnectedFloppyDrives);
            Assert.Equal(1, session.Floppy.ConnectedDrives);
            Assert.Equal(ExternalDriveOptions, viewModel.ExternalFloppyDriveOptions);
            Assert.False(viewModel.IsDf1Visible);
            Assert.False(viewModel.IsDf2Visible);
            Assert.False(viewModel.IsDf3Visible);

            List<string> changed = [];
            viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? string.Empty);

            viewModel.SelectedExternalFloppyDrives = 3;
            Assert.Equal(4, session.ConnectedFloppyDrives);
            Assert.Equal(4, session.Floppy.ConnectedDrives);
            Assert.Contains(nameof(AmigaViewModel.SelectedExternalFloppyDrives), changed);
            Assert.Contains(nameof(AmigaViewModel.IsDf1Visible), changed);
            Assert.Contains(nameof(AmigaViewModel.IsDf2Visible), changed);
            Assert.Contains(nameof(AmigaViewModel.IsDf3Visible), changed);
            Assert.True(viewModel.InsertDisk(df0, 0));
            Assert.True(viewModel.InsertDisk(df1, 1));
            Assert.True(viewModel.InsertDisk(df2, 2));
            Assert.True(viewModel.InsertDisk(df3, 3));

            viewModel.SelectedExternalFloppyDrives = 1;
            Assert.Equal(2, session.ConnectedFloppyDrives);
            Assert.Equal(2, session.Floppy.ConnectedDrives);
            Assert.True(viewModel.IsDf1Visible);
            Assert.False(viewModel.IsDf2Visible);
            Assert.False(viewModel.IsDf3Visible);
            Assert.Equal(Path.GetFullPath(df0), session.DiskPath(0));
            Assert.Equal(Path.GetFullPath(df1), session.DiskPath(1));
            Assert.Null(session.DiskPath(2));
            Assert.Null(session.DiskPath(3));
            Assert.False(session.Floppy.HasDisk(2));
            Assert.False(session.Floppy.HasDisk(3));
        }
        finally { Delete(df0, df1, df2, df3); }
    }

    [Theory]
    [InlineData("a600-pal-2m-hdd")]
    [InlineData("a1200-pal-2m-hdd")]
    public void SelectingHddProfileAutoAttachesDefaultHdfWhenPresentAndNonIdeProfileDetachesIt(string profileId)
    {
        using AmigaEmulatorSession session = new(new StubLocalization(), () => null);
        string? expectedHdf = AmigaEmulatorSession.TryResolveDefaultHdfPath("images/amiga/hdd/workbench-40mb.hdf");

        Assert.True(session.SelectProfile(profileId));
        Assert.True(session.IsHdfSupported);
        if (expectedHdf is not null)
        {
            Assert.Equal(expectedHdf, session.HdfPath);
            Assert.True(session.SelectProfile("a500-pal-512k"));
            Assert.False(session.IsHdfSupported);
            Assert.Null(session.HdfPath);
        }
        else
        {
            Assert.Null(session.HdfPath);
        }
    }

    [Fact]
    public void AllProfileDisplayNameKeysResolveInEnglishAndPolishResources()
    {
        foreach (string file in ResourceFiles)
        {
            string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "src", "WpfApp4", "Resources", file));
            string xml = File.ReadAllText(path);
            foreach (AmigaProfile profile in AmigaProfile.All)
                Assert.Contains($"name=\"{profile.DisplayNameKey}\"", xml, StringComparison.Ordinal);
        }
    }

    private static readonly int[] ExternalDriveOptions = [0, 1, 2, 3];
    private static readonly string[] ResourceFiles = ["Strings.resx", "Strings.pl.resx"];
    private static readonly AmigaTrapdoorModule[] A1200TrapdoorModules =
        [AmigaTrapdoorModule.None, AmigaTrapdoorModule.RtcOnly, AmigaTrapdoorModule.Fast4MWithRtc, AmigaTrapdoorModule.Fast8MWithRtc];
    private static readonly AmigaPcmciaCard[] A1200PcmciaOptions =
        [AmigaPcmciaCard.None, AmigaPcmciaCard.Sram1M, AmigaPcmciaCard.Sram2M, AmigaPcmciaCard.Sram4M];
    private static readonly string[] ProfileIds =
        ["a500-pal-512k", "a500-pal-1m", "a500-pal-1m-a590", "a1000-pal-512k", "a500plus-pal-1m", "a500plus-pal-2m", "a600-pal-2m", "a600-pal-2m-hdd", "a1200-pal-2m", "a1200-pal-2m-hdd", "a1200-pal-2m-ec030-32m", "a1200-pal-2m-030-32m", "a500-pal-512k-ec030-16m", "a2000a-pal-1m", "a2000-pal-1m", "a2000-pal-1m-expanded", "a2500-20-pal", "a2500-30-pal", "a3000-16-pal-2m", "a3000-25-pal-2m-4m", "a3000-pal-2m-16m", "a3000-pal-2m-16m-p4", "a4000-030-pal-2m-4m", "a4000-030-pal-2m-16m-p4"];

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
        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        { Current=settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        { Current=updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) => Task.FromResult(Current=UserSettings.CreateDefault(AppTheme.System));
    }

    [Fact]
    public void HostGamepadForPortRoutesMultipleSlotsToPort1AndPort2Simultaneously()
    {
        string romPath = WriteTestKickstart();
        try
        {
            StubSettings settings = new();
            _ = settings.SaveAsync(settings.Current with
            {
                ControllerPortAssignments = new Dictionary<string, List<GamepadPortAssignment>>(StringComparer.OrdinalIgnoreCase)
                {
                    ["amiga"] =
                    [
                        new GamepadPortAssignment(1, 0),
                        new GamepadPortAssignment(2, 1)
                    ]
                }
            });
            FakeGamepad gamepad = new();
            gamepad.StatesBySlot[0] = new GamepadState(true, 0, GamepadButtons.DPadUp, 0, 0, 0, 0, 0, 0);
            gamepad.StatesBySlot[1] = new GamepadState(true, 1, GamepadButtons.DPadRight, 0, 0, 0, 0, 0, 0);

            using AmigaEmulatorSession session = new(new StubLocalization(), () => romPath);
            using AmigaViewModel vm = new(session, settings, new StubLocalization(), gamepadInputService: gamepad);

            _ = session.StepFrame();

            byte[] joy0 = session.ReadMemory(0xDFF00A, 2); // Port 1 (Up = 0x01, 0x00)
            byte[] joy1 = session.ReadMemory(0xDFF00C, 2); // Port 2 (Right = 0x00, 0x03)
            Assert.Equal(0x01, joy0[0]);
            Assert.Equal(0x00, joy0[1]);
            Assert.Equal(0x00, joy1[0]);
            Assert.Equal(0x03, joy1[1]);
        }
        finally
        {
            File.Delete(romPath);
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
