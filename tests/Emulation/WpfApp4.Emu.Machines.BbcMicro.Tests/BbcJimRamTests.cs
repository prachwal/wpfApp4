using WpfApp4.Emu.Machines.BbcMicro;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public sealed class BbcJimRamTests
{
    [Fact]
    public void CpuPagesRamThroughFredAndJim()
    {
        BbcMicroMachine machine = BbcMicroMachine.Create();
        BbcMicroBus bus = machine.Bus;
        Assert.Equal(0xff, bus.Read((ushort)0xfccb));
        bus.SetJimAttached(true);
        Assert.Equal(1, bus.Read((ushort)0xfccb));
        // Select page 1, write FD42, select page 2 and write a different value.
        byte[] code = [0xA9, 0x01, 0x8D, 0xFF, 0xFC, 0xA9, 0x55, 0x8D, 0x42, 0xFD,
            0xA9, 0x02, 0x8D, 0xFF, 0xFC, 0xA9, 0xAA, 0x8D, 0x42, 0xFD, 0xAD, 0x42, 0xFD, 0x4C, 0x17, 0x02];
        for (int i = 0; i < code.Length; i++) bus.Write((ushort)(0x200 + i), code[i]);
        machine.Cpu.SetRegister("PC", 0x200);
        for (int i = 0; i < 9; i++) machine.Cpu.Step();
        Assert.Equal(0xaa, machine.Cpu.GetRegister("A"));
        bus.Write((ushort)0xfcff, 1);
        Assert.Equal(0x55, bus.Read((ushort)0xfd42));
        BbcJimRamState state = bus.Jim!.Capture();
        bus.Write((ushort)0xfcfd, 1);
        Assert.Equal(0xfd, bus.Read((ushort)0xfd42));
        bus.Jim.Restore(state);
        Assert.Equal(0x55, bus.Read((ushort)0xfd42));
        bus.SetJimAttached(false);
        Assert.Equal(0xff, bus.Read((ushort)0xfd42));
    }
}
