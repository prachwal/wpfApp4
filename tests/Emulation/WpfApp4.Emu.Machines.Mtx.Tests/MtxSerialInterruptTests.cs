using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Mtx;
using Xunit;

namespace WpfApp4.Emu.Machines.Mtx.Tests;

public sealed class MtxSerialInterruptTests
{
    private sealed class InterruptLine : IInterruptible
    {
        public bool Asserted { get; set; }
        public void SetIrq(bool asserted) => Asserted = asserted;
        public void RaiseNmi() { }
    }

    [Fact]
    public void BothReceiveInterruptsSurviveSnapshotAndClearIndependently()
    {
        MtxBus bus = new();
        InterruptLine cpu = new();
        bus.AttachCpu(cpu);
        bus.SetInterruptVector = _ => cpu.Asserted = true;
        bus.Out(0x0e, 1); bus.Out(0x0e, 0x10);
        bus.Out(0x0f, 1); bus.Out(0x0f, 0x10);
        Assert.True(bus.ReceiveSerial(0x41));
        Assert.True(bus.ReceiveSerialB(0x42));
        Assert.True(cpu.Asserted);
        MtxBusSnapshot state = bus.CaptureState();

        Assert.Equal(0x41, bus.In(0x0c));
        Assert.True(cpu.Asserted);
        Assert.Equal(0x42, bus.In(0x0d));
        Assert.False(cpu.Asserted);
        bus.RestoreState(state);
        Assert.Equal(0x42, bus.In(0x0d));
        Assert.True(cpu.Asserted);
        Assert.Equal(0x41, bus.In(0x0c));
        Assert.False(cpu.Asserted);
    }
}
