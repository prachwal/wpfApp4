using WpfApp4.Emu.Abstractions;
using Xunit;

namespace WpfApp4.Emu.Machines.Sg1000.Tests;

public class Sg1000Tests
{
    [Fact]
    public void TestSg1000RamMirroring()
    {
        Sg1000Bus bus = new("sg1000");
        bus.Write(0xC000, 0x55);
        Assert.Equal(0x55, bus.Read(0xC400)); // 1 KB mirrored
        Assert.Equal(0x55, bus.Read(0xFC00));

        bus.Write(0xC3FF, 0xAA);
        Assert.Equal(0xAA, bus.Read(0xFFFF));
    }

    [Fact]
    public void TestSc3000RamAndPpi()
    {
        Sg1000Bus bus = new("sc3000");
        bus.Write(0xC000, 0xAA);
        Assert.Equal(0xAA, bus.Read(0xC800)); // 2 KB mirrored
        Assert.NotNull(bus.Ppi);
    }

    [Fact]
    public void TestVdpAndPsgPorts()
    {
        Sg1000Bus bus = new("sg1000");
        bus.WriteIo(0x7F, 0x80);
        bus.WriteIo(0x7F, 0x01);
        bus.WriteIo(0x7F, 0x90); // PSG write
        bus.WriteIo(0xBE, 0x12); // VDP data write
        bus.Advance(4096);

        short[] samples = new short[128];
        int read = bus.ReadSamples(samples);
        Assert.True(read > 0);
        Assert.NotNull(bus.Vdp);
        Assert.NotNull(bus.Psg);

        bus.SetJoystick(1, JoystickButtons.Up | JoystickButtons.Fire);
        Assert.Equal(0xEE, bus.ReadIo(0xDC)); // bit 0 (Up) and bit 4 (Fire) cleared
    }

    [Fact]
    public void TestCartridgeLoadingAndStepping()
    {
        Sg1000Machine machine = new("sg1000");
        machine.Bus.LoadCartridge([0x3E, 0x01, 0x18, 0xFE]); // LD A,1; JR -2
        machine.Reset();

        string disasm = machine.DisassembleAt(0x0000, 1);
        Assert.Contains("LD A", disasm, StringComparison.OrdinalIgnoreCase);

        machine.StepFrame();
        Assert.Equal(1L, machine.FrameNumber);
        Assert.Equal(1, machine.Cpu.GetRegister("A"));

        Sg1000Snapshot snapshot = machine.Capture();
        machine.Reset();
        Assert.Equal(0L, machine.FrameNumber);

        machine.Restore(snapshot);
        Assert.Equal(1L, machine.FrameNumber);
        Assert.Equal(1, machine.Cpu.GetRegister("A"));
    }
}
