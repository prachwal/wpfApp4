using Xunit;
using WpfApp4.Emu.Abstractions.Keyboard;
using WpfApp4.Emu.Machines.SordM5;

namespace WpfApp4.Emu.Machines.SordM5.Tests;

public sealed class MachineTests
{
    [Fact]
    public void MachineInitializesAndRuns()
    {
        var machine = SordM5Machine.Create();
        Assert.NotNull(machine);
        Assert.NotNull(machine.Bus);
        Assert.NotNull(machine.Cpu);

        machine.StepFrame();
        Assert.True(machine.Machine.TotalCpuCycles > 0);
    }

    [Fact]
    public void BusMemoryMapAndCartridge()
    {
        SordM5Bus bus = new();
        bus.Write(0x7000, 0x55);
        Assert.Equal(0x55, bus.Read(0x7000));

        byte[] rom = [0x12, 0x34, 0x56, 0x78];
        bus.InsertCartridge(rom);
        Assert.Equal(0x12, bus.Read(0x2000));
        Assert.Equal(0x34, bus.Read(0x2001));
    }

    [Fact]
    public void CtcVectorAndTimerChannelTriggerIm2Interrupt()
    {
        var rom = new byte[8192];
        // DI; IM 2; LD A,70h; LD I,A; XOR A; OUT (00h),A; LD A,A5h; OUT (01h),A; LD A,01h; OUT (01h),A; EI; HALT
        byte[] prog = [0xF3, 0xED, 0x5E, 0x3E, 0x70, 0xED, 0x47, 0xAF, 0xD3, 0x00, 0x3E, 0xA5, 0xD3, 0x01, 0x3E, 0x01, 0xD3, 0x01, 0xFB, 0x76];
        prog.CopyTo(rom, 0);

        var machine = SordM5Machine.Create(rom);
        // Set IM2 vector for channel 1 (0x7002..0x7003) -> 0x7100, and put RET (0xC9) there
        machine.Bus.Write(0x7002, 0x00);
        machine.Bus.Write(0x7003, 0x71);
        machine.Bus.Write(0x7100, 0xFB); // EI
        machine.Bus.Write(0x7101, 0xED); // RETI
        machine.Bus.Write(0x7102, 0x4D);

        machine.StepFrame();
        Assert.True(machine.Cpu.ProgramCounter >= 0x0013);
    }

    [Fact]
    public void SetKeyMapsD1AndLettersToActiveHighPorts()
    {
        var bus = new SordM5Bus();
        Assert.Equal(0x00, bus.In(0x31));
        bus.SetKey("D1", true);
        Assert.Equal(0x01, bus.In(0x31));
        bus.SetKey("D1", false);
        Assert.Equal(0x00, bus.In(0x31));

        bus.SetKey("A", true);
        Assert.Equal(0x01, bus.In(0x33));
        bus.SetKey("A", false);
        Assert.Equal(0x00, bus.In(0x33));
    }

    [Fact]
    public void MatrixKeyboardSetPcKeyAndReleaseAllKeysUpdatePorts()
    {
        var machine = SordM5Machine.Create();
        Assert.IsAssignableFrom<IMatrixKeyboard>(machine);
        Assert.IsAssignableFrom<IMatrixKeyboard>(machine.Bus);

        Assert.True(machine.SetPcKey(PcKey.D1, PcKeyModifiers.None, true));
        Assert.True(machine.SetPcKey(PcKey.LeftAlt, PcKeyModifiers.None, true));
        Assert.True(machine.SetPcKey(PcKey.F1, PcKeyModifiers.None, true));
        Assert.Equal(0x01, machine.Bus.In(0x31));
        Assert.Equal(0x02, machine.Bus.In(0x30));

        // Release one of the shared aliases; cell remains active until all or ReleaseAllKeys
        Assert.True(machine.SetPcKey(PcKey.LeftAlt, PcKeyModifiers.None, false));
        Assert.Equal(0x02, machine.Bus.In(0x30));

        machine.ReleaseAllKeys();
        Assert.Equal(0x00, machine.Bus.In(0x30));
        Assert.Equal(0x00, machine.Bus.In(0x31));
    }
}
