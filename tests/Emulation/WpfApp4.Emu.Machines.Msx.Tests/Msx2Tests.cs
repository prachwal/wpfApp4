using WpfApp4.Emu.Devices.V9938;

namespace WpfApp4.Emu.Machines.Msx.Tests;

public sealed class Msx2Tests
{
    private static void Register(V9938 vdp, byte register, byte value)
    {
        vdp.Write(1, value);
        vdp.Write(1, (byte)(0x80 | register));
    }

    private static byte Status(V9938 vdp, byte register)
    {
        Register(vdp, 15, register);
        return vdp.Read(1);
    }

    [Fact]
    public void ExpandedSlotAndMapper_KeepSegmentsIndependentAcrossSnapshot()
    {
        var memory = new MsxMemory(new byte[0xC000], msx2: true, subRom: new byte[0x4000]);
        memory.PrimarySlots = 0xFF;
        memory.Write(0xFFFF, 0xAA);
        Assert.Equal(0x55, memory.Read(0xFFFF));
        memory.WriteMapper(1, 17);
        memory.Write(0x4000, 0x42);
        var state = memory.CaptureState();
        memory.WriteMapper(1, 18);
        Assert.Equal(0, memory.Read(0x4000));
        memory.RestoreState(state);
        Assert.Equal(0x42, memory.Read(0x4000));
        Assert.Equal(0xF1, memory.ReadMapper(1));
    }

    [Fact]
    public void Screen5_PaletteAndPackedPixelsRenderAtDoubledWidth()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        Register(vdp, 1, 0x40);
        Register(vdp, 8, 2);
        Register(vdp, 16, 1);
        vdp.Write(2, 0x70);
        vdp.Write(2, 0);
        vdp.Vram[0] = 0x10;
        var frame = new uint[V9938.FrameSize];
        vdp.RenderLine(frame, 0);
        int first = 24 * V9938.FrameWidth + 24;
        Assert.Equal(0xFFFF0000u, frame[first]);
        Assert.Equal(frame[first], frame[first + 1]);
        Assert.NotEqual(frame[first], frame[first + 2]);
    }

    [Fact]
    public void Screen7_PortAccessInterleavesBanks()
    {
        var vdp = new V9938();
        Register(vdp, 0, 10);
        vdp.Write(1, 0);
        vdp.Write(1, 0x40);
        vdp.Write(0, 0x12);
        vdp.Write(0, 0x34);
        Assert.Equal(0x12, vdp.Vram[0]);
        Assert.Equal(0x34, vdp.Vram[0x10000]);
    }

    [Fact]
    public void Screen6_RendersFourPackedColorsAtNativeWidth()
    {
        var vdp = new V9938();
        Register(vdp, 0, 8);
        Register(vdp, 1, 0x40);
        Register(vdp, 8, 2);
        Register(vdp, 16, 1);
        vdp.Write(2, 0x70); vdp.Write(2, 0);
        vdp.Vram[0] = 0x40;
        var frame = new uint[V9938.FrameSize];
        vdp.RenderLine(frame, 0);
        int first = 24 * V9938.FrameWidth + 24;
        Assert.Equal(0xFFFF0000u, frame[first]);
        Assert.NotEqual(frame[first], frame[first + 1]);
    }

    [Fact]
    public void SpriteMode2_CombinesColorsOnTheSameLine()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        Register(vdp, 1, 0x40);
        Register(vdp, 5, 0x40);
        Register(vdp, 6, 0x20);
        vdp.Vram[0x2000] = 255;
        vdp.Vram[0x2004] = 255;
        vdp.Vram[0x2008] = 216;
        vdp.Vram[0x1E00] = 2;
        vdp.Vram[0x1E10] = 0x44;
        vdp.Vram[0x10000] = 0x80;
        var frame = new uint[V9938.FrameSize];
        vdp.RenderLine(frame, 0);
        int first = 24 * V9938.FrameWidth + 24;
        Assert.Equal(0xFFB62424u, frame[first]);
    }

    [Fact]
    public void VerticalAndLineInterrupts_AcknowledgeIndependently()
    {
        var vdp = new V9938();
        Register(vdp, 0, 0x10);
        Register(vdp, 1, 0x20);
        Register(vdp, 19, 3);
        vdp.Scanline(3);
        vdp.Scanline(192);
        Assert.True(vdp.IntPending);
        Assert.Equal(0x80, Status(vdp, 0) & 0x80);
        Assert.True(vdp.IntPending);
        Assert.Equal(1, Status(vdp, 1) & 1);
        Assert.False(vdp.IntPending);
    }

    [Fact]
    public void LogicalMoveToCpu_LeavesLastPixelReadyUntilRead()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        vdp.Vram[0] = 0xAB;
        Register(vdp, 40, 2); Register(vdp, 42, 1); Register(vdp, 46, 0xA0);
        vdp.Advance(8);
        Assert.Equal(0x81, Status(vdp, 2) & 0x81);
        Assert.Equal(0x0A, Status(vdp, 7));
        vdp.Advance(8);
        Assert.Equal(0x0B, Status(vdp, 7));
        Assert.Equal(0, Status(vdp, 2) & 0x81);
    }

    [Fact]
    public void MachineSnapshot_RoundTripsMapperAndRunningCommand()
    {
        var built = MsxMachine.Create(new byte[0xC000], msx2SubRom: new byte[0x4000]);
        var bus = Assert.IsType<MsxBus>(built.Machine.Bus);
        var vdp = bus.Vdp2!;
        bus.Out(0xA8, 0xFF);
        bus.Write(0xFFFF, 0xAA);
        bus.Out(0xFC, 12);
        bus.Write(0x0000, 0x77);
        Register(vdp, 0, 6);
        Register(vdp, 40, 4); Register(vdp, 42, 1);
        Register(vdp, 44, 0xAB); Register(vdp, 46, 0xC0);
        vdp.Advance(8);
        var state = new MsxSaveState(MsxSaveState.CurrentVersion, "cbios-msx2", 0, built.Machine.Cpu.Capture(),
            bus.Memory.CaptureState(), bus.Vdp.CaptureState(), bus.Ay.CaptureState(), bus.CaptureState(), vdp.CaptureState());
        var restored = MsxSaveState.Deserialize(state.Serialize());
        vdp.Advance(8);
        bus.Write(0, 0);
        bus.Memory.RestoreState(restored.Memory);
        vdp.RestoreState(restored.Vdp2!);
        bus.RestoreState(restored.Bus);
        vdp.Advance(8);
        Assert.Equal(0x77, bus.Read(0));
        Assert.Equal(0xAB, vdp.Vram[0]);
        Assert.Equal(0xAB, vdp.Vram[1]);
        Assert.Equal(0, Status(vdp, 2) & 1);
    }

    [Fact]
    public void HighSpeedMove_ResumesAndHonorsReverseOverlap()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        vdp.Vram[0] = 0x12; vdp.Vram[1] = 0x34; vdp.Vram[2] = 0x56;
        Register(vdp, 32, 3); Register(vdp, 36, 5);
        Register(vdp, 40, 4); Register(vdp, 42, 1);
        Register(vdp, 45, 4); Register(vdp, 46, 0xD0);
        Assert.Equal(1, Status(vdp, 2) & 1);
        vdp.Advance(8);
        var state = vdp.CaptureState();
        vdp.Advance(8);
        Assert.Equal(0x12, vdp.Vram[1]);
        Assert.Equal(0x34, vdp.Vram[2]);
        Assert.Equal(0, Status(vdp, 2) & 1);
        vdp.RestoreState(state);
        vdp.Advance(8);
        Assert.Equal(0x12, vdp.Vram[1]);
        Assert.Equal(0x34, vdp.Vram[2]);
    }

    [Fact]
    public void LogicalCpuTransfer_WaitsForEachColor()
    {
        var vdp = new V9938();
        Register(vdp, 0, 6);
        Register(vdp, 40, 2); Register(vdp, 42, 1);
        Register(vdp, 44, 5); Register(vdp, 46, 0xB0);
        vdp.Advance(8);
        Assert.Equal(0x81, Status(vdp, 2) & 0x81);
        vdp.Advance(1000);
        Assert.Equal(0x50, vdp.Vram[0]);
        Register(vdp, 44, 6);
        vdp.Advance(8);
        Assert.Equal(0x56, vdp.Vram[0]);
        Assert.Equal(0, Status(vdp, 2) & 1);
    }
}
