using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Oric;
using Xunit;

namespace WpfApp4.Emu.Machines.Oric.Tests;

public sealed class OricSerialTests
{
    private sealed class InterruptLine : IInterruptible
    {
        public bool Asserted { get; private set; }
        public void SetIrq(bool asserted) => Asserted = asserted;
        public void RaiseNmi() { }
    }

    [Fact]
    public void SerialLoopbackPreservesDiskInterruptAndRegisterSideEffects()
    {
        OricBus bus = new();
        InterruptLine cpu = new();
        bus.AttachCpu(cpu);
        bus.SetSerialAttached(true);
        bus.Serial!.WirePlug = true;
        bus.Write(0x031F, 0x1E); // 9600 baud, 8N1
        bus.Write(0x031E, 0x09); // DTR and receive IRQ
        bus.Write(0x0314, 0x01); // Microdisc IRQ enabled
        bus.Write(0x0310, 0xD8); // force disk interrupt
        bus.Write(0x031C, 0xA5);
        for (int i = 0; i < 6; i++) bus.Advance(3000);

        Assert.True(bus.Serial.Irq);
        Assert.True(cpu.Asserted);
        Assert.True((bus.Peek(0x031D) & 0x88) == 0x88);
        Assert.True(bus.Serial.Irq);
        Assert.True((bus.Read(0x031D) & 0x80) != 0);
        Assert.False(bus.Serial.Irq);
        Assert.True(cpu.Asserted); // disk IRQ still holds the line
        Assert.Equal(0xA5, bus.Read(0x031C));
        Assert.Equal(0, bus.Peek(0x031D) & 0x08);
        _ = bus.Read(0x0310);
        Assert.False(cpu.Asserted);
    }
}
