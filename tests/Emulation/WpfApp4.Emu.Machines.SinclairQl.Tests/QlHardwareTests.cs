using WpfApp4.Emu.Machines.SinclairQl;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.SinclairQl.Tests;

public sealed class QlHardwareTests
{
    [Fact]
    public void BusMapsReadOnlyRomAndProfileRam()
    {
        byte[] rom = new byte[SinclairQlBus.RomLength];
        rom[0] = 0x12;
        Zx8301Video video = new();
        Zx8302Peripheral io = new(video, _ => { });
        SinclairQlBus bus = new(rom, 640 * 1024, io);
        bus.Write(0, 0x34);
        bus.Write(0x20000, 0x56);
        Assert.Equal(0x12, bus.Read(0));
        Assert.Equal(0x56, bus.Read(0x20000));
        Assert.Equal(0xFF, bus.Read(0xC0000));
        Assert.Equal(0x12, bus.Read(0x100000)); // 20-bit address bus wraps
    }

    [Fact]
    public void FourColorPixelsUseEvenGreenAndOddRedPlanes()
    {
        byte[] ram = new byte[0x100000];
        uint[] pixels = new uint[512 * 256];
        ram[0x20000] = 0b0100_0000;
        ram[0x20001] = 0b1100_0000;
        new Zx8301Video().Render(ram, 0, pixels);
        Assert.Equal(0xFFFF0000u, pixels[0]); // odd red only
        Assert.Equal(0xFFFFFFFFu, pixels[1]); // even green + odd red
        Assert.Equal(0xFF000000u, pixels[2]);
    }

    [Fact]
    public void EightColorModeUsesFourTwoPixelGroupsAndSelectedBase()
    {
        byte[] ram = new byte[0x100000];
        uint[] pixels = new uint[512 * 256];
        ram[0x28000] = 0b1000_0000; // green at first group
        ram[0x28001] = 0b1000_0000; // red at first group
        ram[0x20000] = 0xFF;
        new Zx8301Video().Render(ram, 0x88, pixels);
        Assert.Equal(0xFFFFFF00u, pixels[0]);
        Assert.Equal(pixels[0], pixels[1]);
        Assert.Equal(0xFF000000u, pixels[2]);
        new Zx8301Video().Render(ram, 0x82, pixels);
        Assert.All(pixels, pixel => Assert.Equal(0xFF000000u, pixel));
    }

    [Fact]
    public void FlashPhaseAdvancesAndResetsAtTwentyFiveFrames()
    {
        Zx8301Video video = new();
        byte[] ram = new byte[0x100000];
        uint[] pixels = new uint[512 * 256];
        ram[0x20000] = 0x40; // F bit
        video.Render(ram, 0x08, pixels);
        Assert.Equal(0xFF000000u, pixels[0]);
        for (int i = 0; i < 25; i++) video.AdvanceFrame();
        video.Render(ram, 0x08, pixels);
        Assert.Equal(0xFFFFFFFFu, pixels[0]);
        video.ResetFlashPhase();
        video.Render(ram, 0x08, pixels);
        Assert.Equal(0xFF000000u, pixels[0]);
    }

    [Fact]
    public void FlashMarkDoesNotCarryAcrossRasterLines()
    {
        Zx8301Video video = new();
        byte[] ram = new byte[0x100000];
        uint[] pixels = new uint[512 * 256];
        ram[0x20000] = 0x40; // flash mark on line 0 only
        for (int i = 0; i < 25; i++) video.AdvanceFrame();
        video.Render(ram, 0x08, pixels);
        Assert.Equal(0xFFFFFFFFu, pixels[0]);
        Assert.Equal(0xFF000000u, pixels[512]);
    }

    [Fact]
    public void VsyncRetainsCycleRemainderAndAcknowledgePreservesOtherSources()
    {
        int level = 0;
        Zx8301Video video = new();
        Zx8302Peripheral io = new(video, value => level = value);
        io.Advance(150_007);
        Assert.Equal(7, io.CyclesIntoFrame);
        Assert.Equal(0x08, io.PendingInterrupts);
        Assert.Equal(2, level);
        io.Write(0x22, 0xA5); // transmit pending, must survive frame acknowledge
        io.AcknowledgeInterrupt(2);
        Assert.Equal(0x04, io.PendingInterrupts);
        Assert.Equal(1, level);
    }

    [Fact]
    public void TransmitMaskBitsMapToPendingSourceBits()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Write(0x22, 0xA5);
        Assert.Equal(1, io.InterruptLevel);
        io.Write(0x21, 0x80);
        Assert.Equal(0, io.InterruptLevel);
        Assert.Equal(0x04, io.PendingInterrupts);
    }

    [Fact]
    public void IpcResponseIsSerialisedThroughMctrlAcknowledgeAndDataBits()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Ipc.EnqueueKey(0xA5);
        io.Write(0x03, 0x08);
        byte result = 0;
        for (int bit = 7; bit >= 0; bit--)
        {
            byte status = io.Read(0x20);
            Assert.Equal(0x40, status & 0x40);
            if ((status & 0x80) != 0) result |= (byte)(1 << bit);
        }
        Assert.Equal(0xA5, result);
        Assert.Equal(0, io.Read(0x20) & 0xC0);
    }

    [Fact]
    public void IpcStatusMatrixAndBeepCommandsReturnTheExpectedResponses()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Ipc.EnqueueKey(0x41);
        Assert.Equal(1, ReadIpcResponse(io, 0x01));
        Assert.Equal(0x41, ReadIpcResponse(io, 0x08));
        io.Ipc.SetMatrixRow(0xEF);
        Assert.Equal(0xEF, ReadIpcResponse(io, 0x09));
        _ = ReadIpcResponse(io, 0x0A);
        Assert.True(io.Ipc.BeepRequested);
    }

    [Fact]
    public void RtcAdvancesAtExactlyOneSecondPerSevenPointFiveMillionCycles()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.Advance(SinclairQlProfile.CpuClockHz - 1);
        Assert.Equal(0u, io.RtcSeconds);
        io.Advance(1);
        Assert.Equal(1u, io.RtcSeconds);
        Assert.Equal(0, io.Read(0));
        Assert.Equal(0, io.Read(1));
        Assert.Equal(0, io.Read(2));
        Assert.Equal(1, io.Read(3));
    }

    [Fact]
    public void AllInterruptSourcesHonorMasksAndAcknowledgeWithoutLosingVsync()
    {
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.SignalInterrupt(0x1F);
        Assert.Equal(2, io.InterruptLevel);
        io.Write(0x21, 0xE0);
        Assert.Equal(0xFF, io.Read(0x21));
        Assert.Equal(2, io.InterruptLevel); // frame IPL2 is not masked by the three IPL1 masks
        io.AcknowledgeInterrupt(2);
        Assert.Equal(0x17, io.PendingInterrupts);
        Assert.Equal(1, io.InterruptLevel); // external source is not masked
        io.AcknowledgeInterrupt(1);
        Assert.Equal(0, io.PendingInterrupts);
        Assert.Equal(0, io.InterruptLevel);
        io.Write(0x21, 0);
        io.SignalInterrupt(0x07);
        Assert.Equal(1, io.InterruptLevel);
        io.AcknowledgeInterrupt(1);
        Assert.Equal(0, io.PendingInterrupts);
        Assert.Equal(0, io.InterruptLevel);
    }

    [Fact]
    public void MicrodriveStreamMovesOneBytePerThreeHundredCyclesAndSnapshotsRestore()
    {
        byte[] raw = new byte[QlMicrodriveImage.StreamLength];
        raw[0] = 0x52;
        QlMicrodriveImage image = QlMicrodriveImage.Parse(raw);
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.InsertMicrodrive(0, image, writable: true);
        io.Write(0x02, 0x10); // PC_TCTRL microdrive mode
        io.Advance(299);
        Assert.Equal(0, io.Read(0x22));
        io.Advance(1);
        Assert.NotEqual(0, io.Read(0x20) & 0x04);
        Assert.Equal(0x52, io.Read(0x22));
        Zx8302Snapshot snapshot = io.Capture();
        io.Write(0x20, 0x04);
        io.Write(0x22, 0xAA);
        io.Advance(300);
        Assert.Equal(0xAA, image.ReadByte(1));
        io.Restore(snapshot);
        Assert.Equal(0x52, io.Read(0x22));
        Assert.Equal(0x52, io.Capture().DriveStreams[0]![0]);
        Assert.Equal(0, io.Capture().DriveStreams[0]![1]);
    }

    [Fact]
    public void MicrodriveGapIsSignaledWhenTheTimedStreamWraps()
    {
        QlMicrodriveImage image = QlMicrodriveImage.Parse(new byte[QlMicrodriveImage.StreamLength]);
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.InsertMicrodrive(0, image, writable: true);
        io.Write(0x02, 0x10);
        io.Advance(300L * QlMicrodriveImage.StreamLength);
        Assert.Equal(0, io.Capture().DrivePositions[0]);
        Assert.NotEqual(0, io.Read(0x20) & 0x08);
        Assert.NotEqual(0, io.PendingInterrupts & 0x01);
    }

    [Fact]
    public void MicrodriveWriteSetsAndConsumesDriveDirtyFlag()
    {
        QlMicrodriveImage image = QlMicrodriveImage.Parse(new byte[QlMicrodriveImage.StreamLength]);
        Zx8302Peripheral io = new(new Zx8301Video(), _ => { });
        io.InsertMicrodrive(0, image, writable: true);
        io.Write(0x02, 0x10);
        io.Write(0x20, 0x04);
        io.Write(0x22, 0xAB);
        Assert.False(io.ConsumeDriveDirty(0));
        io.Advance(300);
        Assert.Equal(0xAB, image.ReadByte(0));
        Assert.True(io.ConsumeDriveDirty(0));
        Assert.False(io.ConsumeDriveDirty(0));
    }

    [Fact]
    public void MachineSnapshotRestoresCpuMemoryRtcAndVideo()
    {
        SinclairQlMachine machine = SinclairQlMachine.Create(SinclairQlProfile.All[0], new byte[SinclairQlBus.RomLength]);
        machine.Bus.Write(0x20000, 0xAA);
        machine.Peripheral.Advance(SinclairQlProfile.CpuClockHz);
        SinclairQlMachineSnapshot state = machine.Capture();
        machine.Bus.Write(0x20000, 0x55);
        machine.Peripheral.Advance(SinclairQlProfile.CpuClockHz);
        machine.Restore(state);
        Assert.Equal(0xAA, machine.Bus.Read(0x20000));
        Assert.Equal(1u, machine.Peripheral.RtcSeconds);
    }

    private static byte ReadIpcResponse(Zx8302Peripheral io, byte command)
    {
        io.Write(0x03, command);
        byte response = 0;
        for (int bit = 7; bit >= 0; bit--) if ((io.Read(0x20) & 0x80) != 0) response |= (byte)(1 << bit);
        return response;
    }
}

public sealed class LocalQlRomFactAttribute : FactAttribute
{
    public LocalQlRomFactAttribute()
    {
        if (FindLocalRom() is null) Skip = "Optional local Sinclair QL ROM is not present.";
    }

    internal static string? FindLocalRom()
    {
        DirectoryInfo? root = new(Directory.GetCurrentDirectory());
        while (root is not null)
        {
            foreach (string name in new[] { "ql_js.rom", "ql_mg.rom" })
            {
                string path = Path.Combine(root.FullName, "roms", "sinclairql", name);
                if (File.Exists(path) && new FileInfo(path).Length == SinclairQlBus.RomLength) return path;
            }
            root = root.Parent;
        }
        return null;
    }
}

public sealed class SinclairQlRomSmokeTests
{
    [LocalQlRomFact]
    public void LocalFirmwareExecutesAndProducesAFrame()
    {
        string romPath = LocalQlRomFactAttribute.FindLocalRom()!;
        SinclairQlProfile profile = SinclairQlProfile.All.First(p => string.Equals(p.RomFileName, Path.GetFileName(romPath), StringComparison.OrdinalIgnoreCase));
        SinclairQlMachine machine = SinclairQlMachine.Create(profile, File.ReadAllBytes(romPath));
        machine.Machine.Run(1_500_000, CancellationToken.None);
        Assert.InRange(machine.Machine.Cpu.ProgramCounter, 0u, SinclairQlBus.AddressMask);
        uint[] pixels = new uint[512 * 256];
        machine.CopyFrameTo(pixels);
        Assert.Contains(pixels, pixel => pixel != 0xFF000000);
    }
}
