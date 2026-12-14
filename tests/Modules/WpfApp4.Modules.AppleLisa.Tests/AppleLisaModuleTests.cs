using System.ComponentModel;
using System.IO;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Input;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Behaviors;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Machines.AppleLisa;
using WpfApp4.Modules.AppleLisa;
using WpfApp4.Modules.AppleLisa.Services;
using WpfApp4.Services;
using Xunit.Abstractions;

namespace WpfApp4.Modules.AppleLisa.Tests;

public sealed class AppleLisaModuleTests(ITestOutputHelper output)
{
    private static readonly string[] ProfileIds = ["lisa2-5", "lisa2-10"];

    [Theory]
    [InlineData(Key.A, 0xF0)]
    [InlineData(Key.D2, 0xC5)]
    [InlineData(Key.OemQuestion, 0xF5)]
    [InlineData(Key.LeftShift, 0xFE)]
    [InlineData(Key.RightAlt, 0xFA)]
    public void HostKeyboardMapsKeysToLisaCopsEvents(Key key, byte expected)
    {
        Assert.True(AppleLisaKeyboardMap.TryGetKeyCode(key, out byte actual));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void HostKeyboardSendsKeyDownAndUpAndReleasesSharedModifiersOnce()
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"lisa-keyboard-{Guid.NewGuid():N}.rom");
        File.WriteAllBytes(romPath, new byte[0x4000]);
        try
        {
            StubLocalization localization = new();
            using AppleLisaEmulatorSession session = new(localization, _ => romPath);
            using AppleLisaViewModel viewModel = new(session, new StubSettings(), localization);
            IConsoleKeyHandler keyboard = Assert.IsAssignableFrom<IConsoleKeyHandler>(viewModel);

            Assert.True(keyboard.HandleKeyDown(Key.LeftShift, ModifierKeys.None));
            Assert.True(keyboard.HandleKeyDown(Key.RightShift, ModifierKeys.Shift));
            Assert.True(keyboard.HandleKeyDown(Key.A, ModifierKeys.Shift));
            keyboard.HandleKeyUp(Key.A);
            keyboard.HandleKeyUp(Key.LeftShift);
            keyboard.HandleKeyUp(Key.RightShift);

            Assert.Equal(new byte[] { 0x80, 0xFE, 0x80, 0xF0, 0x80, 0x70, 0x80, 0x7E },
                session.Machine.Bus.Cops.Capture().Keys);
        }
        finally
        {
            File.Delete(romPath);
        }
    }

    [Fact]
    public void ModuleRegistersScopedControllerAndMissingRomPreventsStepping()
    {
        ServiceCollection services = new();
        services.AddSingleton<IUserSettingsService, StubSettings>();
        services.AddSingleton<ILocalizationService, StubLocalization>();
        new AppleLisaModule().RegisterServices(services, new ConfigurationBuilder().Build());
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();
        AppleLisaViewModel viewModel = scope.ServiceProvider.GetRequiredService<AppleLisaViewModel>();
        IEmulatorRuntimeController controller = scope.ServiceProvider.GetRequiredService<IEmulatorRuntimeController>();
        AppleLisaEmulatorSession session = scope.ServiceProvider.GetRequiredService<AppleLisaEmulatorSession>();

        Assert.Same(viewModel, controller);
        Assert.True(Assert.IsAssignableFrom<IEmulatorSerialHost>(viewModel).SerialController.IsSerialAvailable);
        Assert.Equal("applelisa", controller.MachineId);
        Assert.Equal("Motorola 68000 + Lisa MMU", session.CpuArchitecture);
        Assert.Equal(ProfileIds, session.Profiles.Select(profile => profile.Id));

        // The registered session loads roms/applelisa/boot_h.rom when the local dump is installed, so the missing-ROM
        // path is checked on a session with an empty locator instead of depending on the developer's roms/ tree.
        using AppleLisaEmulatorSession withoutRom = new(new StubLocalization(), _ => null);
        Assert.False(withoutRom.HasRom);
        Assert.False(withoutRom.StepFrame());
        Assert.Equal(0, withoutRom.TotalCycles);
        Assert.False(withoutRom.TypeText("1")); // nothing to type without firmware
        Assert.False(withoutRom.SetMouse(4, 4, true)); // and no pointer either
        Assert.False(withoutRom.GetPointerPosition().Valid);
        Assert.False(withoutRom.MovePointerTo(400, 200, false));
        Assert.False(withoutRom.FollowPointer(400, 200));   // the host pointer has nothing to steer without a ROM
        Assert.False(withoutRom.SetPointerButton(true));
        Assert.True(Assert.IsAssignableFrom<IEmulatorPointerInput>(viewModel).SetMouse(1, 1, false) || !session.HasRom);
        Assert.True(Assert.IsAssignableFrom<IEmulatorPointerPosition>(viewModel).GetPointerPosition() is { ScreenWidth: 720, ScreenHeight: 364 });
        Assert.Same(viewModel, scope.ServiceProvider.GetRequiredService<IEmulatorPointerInput>());
        Assert.Same(viewModel, scope.ServiceProvider.GetRequiredService<IEmulatorPointerPosition>());
        Assert.Same(viewModel, scope.ServiceProvider.GetRequiredService<IEmulatorDiskDrives>());
        Assert.Same(viewModel, scope.ServiceProvider.GetRequiredService<IEmulatorHardDiskController>());
        Assert.True(session.HasAudioStream);
        Assert.Equal(LisaAudio.SampleRate, session.SampleRate);

        // The host pointer over the picture goes through the same sink the shared raster view binds; the calls must not
        // throw, and before the ROM has set its cursor up ($486/$488 still zero) they move nothing.
        Assert.IsAssignableFrom<IHostMouseSink>(viewModel);
        AppleLisaViewModel sink = viewModel;
        Assert.Equal(session.HasRom, sink.HostMouseActive); // nothing to steer without firmware
        sink.HostMouseSync(300, 200);
        sink.HostMouseMove(4, -4);
        sink.HostMouseButtons(true, false);
        sink.HostMouseButtons(false, false);
        Assert.False(session.GetPointerPosition().Valid);
    }

    [Fact]
    public void RuntimeControlsStartPauseResumeAndPowerOff()
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"lisa-runtime-{Guid.NewGuid():N}.rom");
        File.WriteAllBytes(romPath, new byte[0x4000]);
        try
        {
            StubLocalization localization = new();
            using AppleLisaEmulatorSession session = new(localization, _ => romPath);
            using AppleLisaViewModel viewModel = new(session, new StubSettings(), localization);

            Assert.False(viewModel.IsRunning);
            Assert.True(viewModel.Start());
            Assert.True(viewModel.IsRunning);
            viewModel.StepSingleFrame();
            Assert.True(session.TotalCycles > 0);

            Assert.True(viewModel.Stop()); // pause retains power and guest state
            Assert.False(viewModel.IsRunning);
            Assert.True(viewModel.IsPoweredOn);

            Assert.True(viewModel.Start()); // resume
            Assert.True(viewModel.IsRunning);
            Assert.True(viewModel.PowerOff());
            Assert.False(viewModel.IsRunning);
            Assert.False(viewModel.IsPoweredOn);

            Assert.True(viewModel.PowerOn()); // cold power-on starts the machine again
            Assert.True(viewModel.IsRunning);
        }
        finally
        {
            File.Delete(romPath);
        }
    }

    [Fact]
    public void ProfileSelectorChangesTheLisaConfiguration()
    {
        using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
        using AppleLisaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());

        Assert.Equal("lisa2-5", viewModel.SelectedProfileId);
        Assert.True(viewModel.SelectProfile("lisa2-10"));
        Assert.Equal("lisa2-10", viewModel.SelectedProfileId);
        Assert.False(viewModel.SelectProfile("lisa2-20"));
    }

    [Fact]
    public void DisplayOptionsExposeSharedLisaCrtAndPhosphorControls()
    {
        using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
        using AppleLisaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
        IEmulatorDisplayOptions display = Assert.IsAssignableFrom<IEmulatorDisplayOptions>(viewModel);

        display.ShowScanlines = true;
        display.ScalingMode = MonitorScalingMode.Fit;
        display.PhosphorMode = MonitorPhosphorMode.Green;
        display.CrtStrength = 60;
        display.ColorBleed = 25;
        display.Saturation = 80;
        display.CrtCurvature = 35;
        display.CrtGlow = 20;

        Assert.True(display.ShowScanlines);
        Assert.Equal(MonitorScalingMode.Fit, display.ScalingMode);
        Assert.Equal(MonitorPhosphorMode.Green, display.PhosphorMode);
        Assert.Equal((60, 25, 80, 35, 20), (display.CrtStrength, display.ColorBleed, display.Saturation, display.CrtCurvature, display.CrtGlow));
    }

    [Fact]
    public void CpuDebuggerReadsLisaRegistersMemoryDisassemblyAndBreakpoints()
    {
        string romPath = Path.Combine(Path.GetTempPath(), $"lisa-debugger-{Guid.NewGuid():N}.rom");
        byte[] rom = new byte[0x4000];
        rom[3] = 0x80; // initial supervisor stack pointer $00000480
        rom[5] = 0xFE; rom[7] = 0xF6; // reset PC $00FE00F6
        rom[0xF6] = 0x4E; rom[0xF7] = 0x71; // NOP
        File.WriteAllBytes(romPath, rom);
        try
        {
            StubLocalization localization = new();
            using AppleLisaEmulatorSession session = new(localization, _ => romPath);
            using AppleLisaViewModel viewModel = new(session, new StubSettings(), localization);
            const uint address = 0x00FE00F6;

            Assert.True(viewModel.HasDebugger);
            Assert.Equal(0x00FF_FFFFu, viewModel.MaximumDebugAddress);
            Assert.Equal(address, viewModel.ReadRegisters().Single(register => register.Name == "PC").Value);
            Assert.Equal(new byte[] { 0x4E, 0x71 }, viewModel.ReadMemory(address, 2));
            Assert.Contains("NOP", viewModel.DisassembleAt(address, 1), StringComparison.Ordinal);
            Assert.True(viewModel.ToggleBreakpoint(address));
            Assert.Equal(address, Assert.Single(viewModel.GetBreakpoints()));
            viewModel.Debugger.Refresh();
            Assert.Contains("NOP", viewModel.Debugger.DisassemblyText, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(romPath);
        }
    }

    /// <summary>
    /// The click as the module sees it: with the local boot ROM installed, the pointer is steered onto "STARTUP FROM ..."
    /// with <see cref="AppleLisaEmulatorSession.MovePointerTo"/> and <c>set_mouse</c> with a zero delta and the button down
    /// is the click itself. The ROM answers by leaving its hit loop and drawing the next stage, which the session shows as
    /// a different frame and a program counter outside $FE2D0C-$FE2D34. Skipped when the local ROM is not installed.
    /// </summary>
    [LisaRomFact]
    public void ClickOnTheStartupFromRegionThroughTheSessionLeavesTheHitLoop()
    {
        using AppleLisaEmulatorSession session = new(new StubLocalization(), LisaRom.Path);
        Assert.True(session.HasRom);

        int frames = 0;
        while (frames++ < 1_000 && !session.GetPointerPosition().Valid) Assert.False(session.StepFrame());
        Assert.True(session.GetPointerPosition().Valid, "the ROM has to set its pointer up");

        Assert.True(session.MovePointerTo(420, 182, false)); // onto the "STARTUP FROM ..." region
        for (int i = 0; i < 120 && !session.GetPointerPosition().Reached; i++) _ = session.StepFrame();
        Assert.True(session.GetPointerPosition().Reached, "the servo has to reach the region");
        Assert.Equal((420, 182), (session.GetPointerPosition().X, session.GetPointerPosition().Y));
        int hovered = DarkPixels(session);

        Assert.True(session.SetMouse(0, 0, true)); // the click: a button event and no motion
        for (int i = 0; i < 60; i++) _ = session.StepFrame();
        int afterClick = DarkPixels(session);
        uint pc = ReadProgramCounter(session);
        output.WriteLine($"session click: dark {hovered} -> {afterClick} PC=${pc:X6} frames={frames}");
        Assert.NotEqual(hovered, afterClick);
        Assert.False(pc is >= 0x00FE_2D0C and <= 0x00FE_2D34, $"the hit loop has to be left, PC=${pc:X6}");
        Assert.True(session.GetPointerPosition().LeftButton); // the button is held until the host releases it
    }

    private static uint ReadProgramCounter(AppleLisaEmulatorSession session) =>
        (uint)session.ReadRegisters().First(register => register.Name == "PC").Value;

    private static int DarkPixels(AppleLisaEmulatorSession session)
    {
        long version = 0;
        uint[] pixels = new uint[session.FrameWidth * session.FrameHeight];
        Assert.True(session.TryRender(ref version, pixels));
        int dark = 0;
        foreach (uint pixel in pixels) if ((pixel & 0x00FF_FFFF) != 0x00FF_FFFF) dark++;
        return dark;
    }

    [Fact]
    public void SerialPanelCarriesSccChannelABothWaysAndFollowsARebuiltMachine()
    {
        using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
        StubSerialFactory factory = new();
        SerialLink link = new([factory]);
        session.SerialSocket.Link = link;
        Assert.True(link.Attach("stub"));
        Assert.False(session.StepFrame()); // no ROM: the cable is served anyway

        Scc8530 scc = session.Machine.Bus.Scc;
        WriteRegister(scc, 5, 0x08);
        scc.WriteData(0, 0x41);
        WriteRegister(scc, 3, 0x01);
        factory.Peripheral!.Input.Enqueue((byte)'B');
        Assert.False(session.StepFrame());

        Assert.Equal((byte)'B', scc.ReadData(0));
        session.PowerCycle();
        Assert.False(session.StepFrame());
        WriteRegister(session.Machine.Bus.Scc, 5, 0x08);
        session.Machine.Bus.Scc.WriteData(0, 0x43);
        Assert.Equal("AC"u8.ToArray(), factory.Peripheral.Received);
    }

    [Fact]
    public void SessionInsertsAndEjectsAFloppyImageAndReportsItThroughMediaInUse()
    {
        string path = TempDisk();
        try
        {
            using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
            Assert.True(session.InsertDisk(path));
            Assert.Equal(Path.GetFullPath(path), session.MountedDiskPath);
            Assert.Equal(new MediaUse("disk-0", Path.GetFullPath(path), true), Assert.Single(session.MediaInUse)); // a normal file is claimed for writing
            Assert.NotNull(session.Machine.Bus.Floppy.Disk);
            Assert.True(session.DiskDrives[0] is { Writable: true, UnsavedChanges: false });
            Assert.Equal(Path.GetFullPath(path), session.DiskDrives[0].Path);
            session.Reset(); // the drive keeps its medium across a machine reset
            Assert.NotNull(session.Machine.Bus.Floppy.Disk);
            session.PowerCycle(); // and across the machine rebuilt for a power cycle
            Assert.NotNull(session.Machine.Bus.Floppy.Disk);
            Assert.Equal(Path.GetFullPath(path), session.MountedDiskPath);
            Assert.True(session.EjectDisk());
            Assert.Null(session.MountedDiskPath); Assert.Empty(session.MediaInUse); Assert.Null(session.Machine.Bus.Floppy.Disk);
            Assert.False(session.InsertDisk(path, 1)); // there is one drive
            Assert.False(session.EjectDisk(1));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SessionRefusesASecondDiskAndABadImageWithAMessage()
    {
        string good = TempDisk(), bad = Path.Combine(Path.GetTempPath(), $"lisa-{Guid.NewGuid():N}.dc42");
        File.WriteAllBytes(bad, new byte[1000]);
        try
        {
            using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
            Assert.True(session.InsertDisk(good));
            Assert.False(session.InsertDisk(good)); // the drive holds a disk: it is ejected, never swapped
            Assert.Equal("AppleLisa_DriveOccupied", session.LastError);
            Assert.Equal(Path.GetFullPath(good), session.MountedDiskPath);
            Assert.True(session.EjectDisk());

            Assert.False(session.InsertDisk(bad));
            Assert.Contains("409600", session.LastError);
            Assert.Null(session.MountedDiskPath); Assert.Null(session.Machine.Bus.Floppy.Disk);
            Assert.False(session.InsertDisk(Path.Combine(Path.GetTempPath(), "no-such-lisa-disk.dc42")));
            Assert.Null(session.MountedDiskPath);
        }
        finally { File.Delete(good); File.Delete(bad); }
    }

    [Fact]
    public void WritableFileBelongsToOneSessionAtATime()
    {
        string path = TempDisk();
        try
        {
            using AppleLisaEmulatorSession first = new(new StubLocalization(), _ => null);
            using AppleLisaEmulatorSession second = new(new StubLocalization(), _ => null);
            Assert.True(first.InsertDisk(path));
            Assert.False(second.InsertDisk(path));
            Assert.Equal(MediaInUseException.MessageKey, second.LastError);
            Assert.True(first.EjectDisk());
            Assert.True(second.InsertDisk(path)); // and the claim is free again
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// Unsaved writes stay in the image until a save or an eject writes them back; the session closes with the same write.
    /// </summary>
    [Fact]
    public void SaveAndEjectWriteTheUnsavedSectorBackToTheFile()
    {
        string path = TempDisk();
        try
        {
            int offset = DiskCopyDataOffset + SectorIndex * LisaDiskImage.SectorBytes;
            using (AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null))
            {
                Assert.True(session.InsertDisk(path));
                Assert.False(session.DiskDrives[0].UnsavedChanges);
                ChangeSector(session, 0x5A);
                Assert.True(session.DiskDrives[0].UnsavedChanges);
                Assert.Equal(0, File.ReadAllBytes(path)[offset]); // still the file as it was
                Assert.True(session.SaveDisk());
                Assert.Equal(0x5A, File.ReadAllBytes(path)[offset]);
                Assert.False(session.DiskDrives[0].UnsavedChanges); // saved: nothing is left to write

                ChangeSector(session, 0x6B);
                Assert.True(session.EjectDisk());
                Assert.Equal(0x6B, File.ReadAllBytes(path)[offset]); // the eject wrote it back
                Assert.Null(session.Machine.Bus.Floppy.Disk);
                Assert.False(session.SaveDisk()); // the drive is empty
                Assert.Equal("AppleLisa_NoDisk", session.LastError);
            }

            // The file is still a Disk Copy 4.2 image whose checksums match the written data.
            Assert.Equal(0x6B, LisaDiskImage.Load(File.ReadAllBytes(path)).GetSectorData(SectorIndex)[0]);
        }
        finally { File.Delete(path); }
    }

    /// <summary>Closing the session writes what the drive still holds, without the user having to eject it.</summary>
    [Fact]
    public void ClosingTheSessionWritesTheDiskBackAndReleasesTheFile()
    {
        string path = TempDisk();
        try
        {
            int offset = DiskCopyDataOffset + SectorIndex * LisaDiskImage.SectorBytes;
            using (AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null))
            {
                Assert.True(session.InsertDisk(path));
                ChangeSector(session, 0x11);
                Assert.Equal(0, File.ReadAllBytes(path)[offset]);
            }
            Assert.Equal(0x11, File.ReadAllBytes(path)[offset]);

            using AppleLisaEmulatorSession next = new(new StubLocalization(), _ => null);
            Assert.True(next.InsertDisk(path)); // the closed session gave the file up
        }
        finally { File.Delete(path); }
    }

    /// <summary>The controller can take the medium out on its own (the ROM's eject command): the slot still holds the image, so the next insert writes it out first.</summary>
    [Fact]
    public void AnEjectThroughTheControllerStillWritesTheSlotOut()
    {
        string first = TempDisk(), second = TempDisk();
        try
        {
            using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
            Assert.True(session.InsertDisk(first));
            ChangeSector(session, 0x7C);
            Assert.NotNull(session.Machine.Bus.Floppy.Eject()); // behind the session's back
            Assert.True(session.InsertDisk(second));
            Assert.Equal(0x7C, File.ReadAllBytes(first)[DiskCopyDataOffset + SectorIndex * LisaDiskImage.SectorBytes]);
            Assert.Equal(Path.GetFullPath(second), session.MountedDiskPath);
        }
        finally { File.Delete(first); File.Delete(second); }
    }

    /// <summary>A file someone else changed meanwhile is never overwritten: the drive carries on in a file beside it.</summary>
    [Fact]
    public void AFileChangedOutsideIsNotOverwrittenAndTheDriveContinuesBesideIt()
    {
        string path = TempDisk();
        string? conflict = null;
        try
        {
            int offset = DiskCopyDataOffset + SectorIndex * LisaDiskImage.SectorBytes;
            using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
            Assert.True(session.InsertDisk(path));
            byte[] outside = LisaDiskImage.Blank().ToFileBytes();
            outside[offset + 1] = 0x99; // the same size, other content: a change made outside
            File.WriteAllBytes(path, outside);
            ChangeSector(session, 0x22);
            Assert.True(session.SaveDisk());
            conflict = session.MountedDiskPath;
            Assert.NotEqual(Path.GetFullPath(path), conflict);
            Assert.Contains(".conflict-", conflict);
            Assert.Equal(outside, File.ReadAllBytes(path)); // the other change is intact
            Assert.Equal(0x22, File.ReadAllBytes(conflict!)[offset]);
        }
        finally { File.Delete(path); if (conflict is not null && File.Exists(conflict)) File.Delete(conflict); }
    }

    /// <summary>The panel binds five computed disk properties; every one of them is raised on insert, save and eject.</summary>
    [Fact]
    public void ViewModelDiskPanelRaisesEveryComputedPropertyItBinds()
    {
        string path = TempDisk();
        try
        {
            using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
            using AppleLisaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
            Assert.False(viewModel.IsDiskInserted);
            Assert.Equal("AppleLisa_NoDisk", viewModel.DiskName); // the stub localization answers with the key
            List<string?> changed = [];
            viewModel.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

            Assert.True(viewModel.InsertDisk(path));
            AssertSaid(changed, nameof(AppleLisaViewModel.IsDiskInserted), nameof(AppleLisaViewModel.IsDiskUnsaved),
                nameof(AppleLisaViewModel.DiskName), nameof(AppleLisaViewModel.DiskDrives), nameof(AppleLisaViewModel.MediaError));
            Assert.True(viewModel.IsDiskInserted);
            Assert.Equal(Path.GetFileName(path), viewModel.DiskName);
            Assert.Equal(Path.GetFullPath(path), Assert.Single(viewModel.DiskDrives).Path);
            Assert.Equal(Path.GetFullPath(path), viewModel.GetStatus().MountedDiskPath);
            Assert.Null(viewModel.MediaError);

            ChangeSector(session, 0x5A); // the guest wrote a sector
            Assert.EndsWith("AppleLisa_Unsaved", viewModel.DiskName, StringComparison.Ordinal);
            changed.Clear();
            Assert.True(Assert.IsAssignableFrom<IEmulatorDiskDrives>(viewModel).SaveDisk());
            Assert.Contains(nameof(AppleLisaViewModel.IsDiskUnsaved), changed);
            Assert.False(viewModel.IsDiskUnsaved);
            Assert.Equal(Path.GetFileName(path), viewModel.DiskName);

            changed.Clear();
            Assert.True(viewModel.EjectDisk());
            Assert.Contains(nameof(AppleLisaViewModel.IsDiskInserted), changed);
            Assert.Contains(nameof(AppleLisaViewModel.DiskName), changed);
            Assert.False(viewModel.IsDiskInserted);
            Assert.Null(viewModel.GetStatus().MountedDiskPath);
        }
        finally { File.Delete(path); }
    }

    private static void AssertSaid(List<string?> changed, params string[] names)
    {
        foreach (string name in names) Assert.Contains(name, changed);
    }

    /// <summary>
    /// Version 1 of the save state stored the user context as a whole number per MMU latch, which can be 2 or 3; the current
    /// MMU keeps one bit per latch and refuses anything above 1. The loader therefore masks the two fields of an old file
    /// (<see cref="AppleLisaEmulatorSession"/>, <c>Migrate</c>) instead of rejecting it, and the next save writes version 3.
    /// </summary>
    [Fact]
    public void AnOldSaveStateMigratesItsUserContextBitsInsteadOfFailing()
    {
        using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
        JsonNode state = JsonNode.Parse(session.SaveState())!;
        Assert.Equal(4, state["Version"]!.GetValue<int>());

        state["Version"] = 1; // a file written before the MMU kept one bit per latch
        JsonNode mmu = state["Machine"]!["Bus"]!["Mmu"]!;
        mmu["Segment1Context"] = 3;
        mmu["Segment2Context"] = 2;
        session.LoadState(Encoding.UTF8.GetBytes(state.ToJsonString()));

        JsonNode saved = JsonNode.Parse(session.SaveState())!;
        output.WriteLine($"migrated: version={saved["Version"]!.GetValue<int>()} " +
                         $"latches={saved["Machine"]!["Bus"]!["Mmu"]!["Segment1Context"]!.GetValue<int>()}/" +
                         $"{saved["Machine"]!["Bus"]!["Mmu"]!["Segment2Context"]!.GetValue<int>()}");
        Assert.Equal(4, saved["Version"]!.GetValue<int>());
        Assert.Equal(1, saved["Machine"]!["Bus"]!["Mmu"]!["Segment1Context"]!.GetValue<int>()); // 3 & 1
        Assert.Equal(0, saved["Machine"]!["Bus"]!["Mmu"]!["Segment2Context"]!.GetValue<int>()); // 2 & 1
    }

    /// <summary>
    /// Version 2 files were written before the floppy controller kept its state in the bus snapshot, so they carry no such
    /// member at all; an absent nullable member reads as null and the file has to load, then save as version 3. The medium
    /// itself is not part of a snapshot (the drive keeps it), so it is still in the drive afterwards.
    /// </summary>
    [Fact]
    public void AVersionTwoSaveStateWithoutTheFloppyControllerLoadsAndSavesAsVersionThree()
    {
        string path = TempDisk();
        try
        {
            using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
            Assert.True(session.InsertDisk(path));
            JsonNode state = JsonNode.Parse(session.SaveState())!;
            Assert.Equal(4, state["Version"]!.GetValue<int>());

            // What this build writes as null was not in a version 2 file at all; the loader takes the missing member as null.
            JsonObject bus = state["Machine"]!["Bus"]!.AsObject();
            foreach (string name in bus.Select(member => member.Key).ToList()) if (bus[name] is null) _ = bus.Remove(name);
            state["Version"] = 2;
            session.LoadState(Encoding.UTF8.GetBytes(state.ToJsonString()));

            Assert.NotNull(session.Machine.Bus.Floppy.Disk);
            Assert.Equal(Path.GetFullPath(path), session.MountedDiskPath);
            Assert.Equal(4, JsonNode.Parse(session.SaveState())!["Version"]!.GetValue<int>());
        }
        finally { File.Delete(path); }
    }

    /// <summary>A version this build does not know is refused instead of being guessed at.</summary>
    [Fact]
    public void AnUnknownSaveStateVersionIsRefused()
    {
        using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
        JsonNode state = JsonNode.Parse(session.SaveState())!;
        state["Version"] = 5;
        Assert.Throws<InvalidDataException>(() => session.LoadState(Encoding.UTF8.GetBytes(state.ToJsonString())));
    }

    [Fact]
    public void HardDiskCanBeAttachedEjectedAndSavedThroughSessionAndViewModel()
    {
        string path = Path.Combine(Path.GetTempPath(), $"lisa-profile-{Guid.NewGuid():N}.img");
        File.WriteAllBytes(path, LisaProFileImage.CreateBlank().ToFileBytes());
        try
        {
            using AppleLisaEmulatorSession session = new(new StubLocalization(), _ => null);
            using AppleLisaViewModel viewModel = new(session, new StubSettings(), new StubLocalization());
            Assert.False(viewModel.IsHardDiskInserted);

            Assert.True(viewModel.InsertHardDisk(path, writable: true));
            Assert.True(viewModel.IsHardDiskInserted);
            Assert.True(session.Machine.Bus.ProFile.DriveAttached);
            Assert.Equal(Path.GetFileName(path), viewModel.HardDisk?.ImageName);

            byte[] block = new byte[LisaProFileImage.BlockSize];
            block[0] = 0x55;
            Assert.True(session.Machine.Bus.ProFile.Image!.TryWriteBlock(10, block));

            Assert.True(viewModel.EjectHardDisk());
            Assert.False(viewModel.IsHardDiskInserted);
            Assert.False(session.Machine.Bus.ProFile.DriveAttached);
            Assert.Equal(0x55, File.ReadAllBytes(path)[10 * LisaProFileImage.BlockSize]);
        }
        finally { File.Delete(path); }
    }

    [LisaRomFact]
    public void RelativePointerModeActivatesOnServoStallAndResetsOnReset()
    {
        using AppleLisaEmulatorSession session = new(new StubLocalization(), LisaRom.Path);
        Assert.False(session.IsRelativePointerMode);

        session.Machine.Bus.Ram[0x486] = 0x01;
        session.Machine.Bus.Ram[0x487] = 0x68; // 360
        session.Machine.Bus.Ram[0x488] = 0x00;
        session.Machine.Bus.Ram[0x489] = 0xB6; // 182
        session.Machine.Bus.CopsVia.Write(11, 0x01);
        session.Machine.Bus.CopsVia.Write(12, 0x09);
        session.Machine.Bus.CopsVia.Write(15, 0x70);
        session.Machine.Bus.CopsVia.Write(3, 0xFF);
        session.Machine.Bus.CopsVia.Write(3, 0x00);
        session.Machine.Bus.CopsVia.Write(14, 0x82);
        Assert.True(session.GetPointerPosition().Valid);

        // Step single instructions while draining COPS so the ROM cannot process the packets and $0486/$0488 stays frozen.
        Assert.True(session.FollowPointer(500, 300));
        for (int i = 0; i < 30 && !session.IsRelativePointerMode; i++)
        {
            session.StepInstruction();
            while (session.Machine.Bus.Cops.HasWork)
            {
                _ = session.Machine.Bus.CopsVia.Read(1);
                session.Machine.Bus.Cops.Advance(10_000);
            }
        }

        Assert.True(session.IsRelativePointerMode);
        Assert.False(session.FollowPointer(100, 100));

        Assert.True(session.QueueRelativeMouse(0.6, 0.0));
        Assert.Equal(0, session.Machine.Bus.Cops.QueuedKeys);
        Assert.True(session.QueueRelativeMouse(0.6, 0.0));
        Assert.True(session.Machine.Bus.Cops.QueuedKeys > 0);

        session.Reset();
        Assert.False(session.IsRelativePointerMode);
    }

    private static void WriteRegister(Scc8530 scc, byte register, byte value)
    {
        scc.WriteControl(0, register);
        scc.WriteControl(0, value);
    }

    /// <summary>A blank 400K image as a Disk Copy 4.2 file: 0x54 header bytes, then the sectors, then the tags.</summary>
    private static string TempDisk()
    {
        string path = Path.Combine(Path.GetTempPath(), $"lisa-{Guid.NewGuid():N}.dc42");
        File.WriteAllBytes(path, LisaDiskImage.Blank().ToFileBytes());
        return path;
    }

    /// <summary>Disk Copy 4.2 header; the data area follows it.</summary>
    private const int DiskCopyDataOffset = 0x54;

    /// <summary>Linear sector of track 2, side 0, sector 3 (track-major, then side, then sector).</summary>
    private const int SectorIndex = (2 * LisaDiskImage.Sides + 0) * LisaDiskImage.SectorsPerTrack + 3;

    private static void ChangeSector(AppleLisaEmulatorSession session, byte value)
        => session.Machine.Bus.Floppy.Disk!.SetSector(2, 0, 3, new byte[LisaDiskImage.TagBytes], Enumerable.Repeat(value, LisaDiskImage.SectorBytes).ToArray());

    /// <summary>The local boot ROM of the Lisa, if the developer has it: the ROM-gated test is skipped otherwise.</summary>
    private static class LisaRom
    {
        internal static readonly string? Found = Find();

        internal static string? Path(string _) => Found;

        private static string? Find()
        {
            for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            {
                string candidate = System.IO.Path.Combine(directory.FullName, "roms", "applelisa", "boot_h.rom");
                if (File.Exists(candidate) && new FileInfo(candidate).Length == 0x4000) return candidate;
            }
            return null;
        }
    }

    private sealed class LisaRomFactAttribute : FactAttribute
    {
        public LisaRomFactAttribute()
        {
            if (LisaRom.Found is null) Skip = "Optional local Apple Lisa boot ROM is not present.";
        }
    }

    private sealed class StubSerialFactory : ISerialPeripheralFactory
    {
        public string Id => "stub";
        public string NameKey => "stub";
        public StubSerialPeripheral? Peripheral { get; private set; }
        public ISerialPeripheral Create() => Peripheral = new StubSerialPeripheral();
    }

    private sealed class StubSerialPeripheral : ISerialPeripheral
    {
        public List<byte> Received { get; } = [];
        public Queue<byte> Input { get; } = new();
        public string Status => "ready";
        public void Receive(byte value) => Received.Add(value);
        public bool TryRead(out byte value) => Input.TryDequeue(out value);
        public void Dispose() { }
    }

    private sealed class StubLocalization : ILocalizationService
    {
        public CultureInfo CurrentCulture { get; private set; } = CultureInfo.GetCultureInfo("en-US");
        public string this[string key] => key;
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
        { Current = settings; SettingsChanged?.Invoke(this, Current); return Task.CompletedTask; }
        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        { Current = updater(Current); SettingsChanged?.Invoke(this, Current); return Task.FromResult(Current); }
        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current = UserSettings.CreateDefault(AppTheme.System));
    }
}
