using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.AppleLisa;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

public sealed class LisaVblankTests
{
    [Fact]
    public void MaskRegistersDisableAndEnableVblankInterruptWithoutAcknowledge()
    {
        AppleLisaBus bus = new(new byte[0x4000], 512 * 1024);
        bus.Mmu.SetSegment(0, 0, 0x50, 0x7000);

        bus.WriteByte(0x401A, 0, M68kFunctionCode.SupervisorData); // Physical $E01A: set mask, enable IRQ.
        Assert.True(bus.VblankMasked);

        bus.RaiseVblank();
        bus.WriteByte(0x4018, 0, M68kFunctionCode.SupervisorData); // Physical $E018: reset mask, disable IRQ.

        Assert.False(bus.VblankMasked);
        Assert.True(bus.VblankPending);
        Assert.Equal(0xF1, bus.AcknowledgeInterrupt(1));
        Assert.False(bus.VblankPending);
    }
}
