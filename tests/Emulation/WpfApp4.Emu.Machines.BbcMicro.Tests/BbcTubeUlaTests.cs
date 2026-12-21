using WpfApp4.Emu.Machines.BbcMicro;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public sealed class BbcTubeUlaTests
{
    [Fact]
    public void TubeCpuBootsFromMirroredRomAndExchangesWithHost()
    {
        byte[] rom = new byte[2048];
        // LDA $FEF8 disables ROM. Execution then continues in the underlying RAM.
        rom[0] = 0xAD; rom[1] = 0xF8; rom[2] = 0xFE;
        rom[0x7fc] = 0x00; rom[0x7fd] = 0xF0;
        BbcMicroBus bus = new(tubeRom: rom);
        BbcTube6502 tube = Assert.IsType<BbcTube6502>(bus.Tube);
        Assert.Equal(0xF000u, tube.Cpu.ProgramCounter);
        // LDA #$42 / STA $FEF9 / JMP $F008
        byte[] code = [0xA9, 0x42, 0x8D, 0xF9, 0xFE, 0x4C, 0x08, 0xF0];
        for (int i = 0; i < code.Length; i++) tube.Write((uint)(0xF003 + i), code[i]);
        bus.Advance(16);
        Assert.Equal(0x80, bus.Read((ushort)0xFEE0) & 0x80);
        BbcMicroBusSnapshot snapshot = bus.CaptureState();
        Assert.Equal(0x42, bus.Read((ushort)0xFEE1));
        bus.RestoreState(snapshot);
        Assert.Equal(0x42, bus.Read((ushort)0xFEF1));
        Assert.Equal(0xAD, rom[0]);
    }

    [Fact]
    public void ChannelOneFifoAndInterruptsFollowTransfers()
    {
        BbcTubeUla tube = new();
        tube.HostWrite(0, 0x83);
        tube.HostWrite(1, 0x42);
        Assert.True(tube.ParasiteIrq);
        Assert.Equal(0x42, tube.ParasiteRead(1));
        Assert.False(tube.ParasiteIrq);
        for (int i = 0; i < 24; i++) tube.ParasiteWrite(1, (byte)i);
        Assert.Equal(0, tube.ParasiteRead(0) & 0x40);
        BbcTubeState state = tube.Capture();
        Assert.Equal(0, tube.HostRead(1));
        tube.Restore(state);
        for (int i = 0; i < 24; i++) Assert.Equal(i, tube.HostRead(1));
        Assert.Equal(0, tube.HostRead(0) & 0x80);
        tube.ParasiteWrite(7, 0x55);
        Assert.True(tube.HostIrq);
        Assert.Equal(0x55, tube.HostRead(7));
        Assert.False(tube.HostIrq);
    }

    [Fact]
    public void TwoByteChannelWaitsForSecondByteAndResetClearsQueues()
    {
        BbcTubeUla tube = new();
        tube.HostWrite(0, 0x98);
        tube.HostWrite(5, 0x11);
        Assert.False(tube.ParasiteNmi);
        tube.HostWrite(5, 0x22);
        Assert.True(tube.ParasiteNmi);
        Assert.Equal(0x11, tube.ParasiteRead(5));
        Assert.Equal(0x22, tube.ParasiteRead(5));
        Assert.False(tube.ParasiteNmi);
        tube.HostWrite(1, 0x33);
        tube.Reset();
        Assert.Equal(0, tube.ParasiteRead(0) & 0x80);
    }
}
