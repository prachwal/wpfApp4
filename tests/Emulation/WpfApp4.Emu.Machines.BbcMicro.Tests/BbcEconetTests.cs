using WpfApp4.Emu.Machines.BbcMicro;
using WpfApp4.Emu.Abstractions;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public sealed class BbcEconetTests
{
    [Fact]
    public void CollisionAndCorruptFrameAreReported()
    {
        BbcEconetNetwork network = new() { ClockEnabled = true };
        BbcMc6854 a = new(), b = new();
        network.Connect(a); network.Connect(b);
        a.Write(0, 0x40); b.Write(0, 0x40);
        a.Write(3, 0x55); b.Write(3, 0xaa);
        network.Clock();
        Assert.Equal(0x10, a.Read(0) & 0x10);
        Assert.Equal(0x10, b.Read(0) & 0x10);

        a.Reset(); b.Reset();
        a.Write(0, 0x40); b.Write(0, 0x80);
        a.Write(3, 0x55);
        for (int i = 0; i < 80; i++)
        {
            int? bit = a.TransmitBit();
            if (bit is not null) b.ReceiveBit(i == 10 ? bit.Value ^ 1 : bit.Value);
        }
        Assert.Equal(0x10, b.Read(1) & 0x10);
    }

    [Fact]
    public void BusGatesAdlcNmiAndRestoresStationState()
    {
        BbcEconetNetwork network = new() { ClockEnabled = true };
        BbcMicroBus a = new(), b = new();
        a.ConnectEconet(network); b.ConnectEconet(network);
        InterruptCounter interrupts = new();
        b.AttachCpu(interrupts);
        Assert.Equal(2, b.Read((ushort)0xfe18));
        b.Write((ushort)0xfea0, 0x82);
        a.Write((ushort)0xfea0, 0x40);
        a.Write((ushort)0xfea3, 0x7e);
        for (int i = 0; i < 80; i++) network.Clock();
        b.Advance(1);
        Assert.Equal(0, interrupts.Nmis);
        _ = b.Read((ushort)0xfe20);
        Assert.Equal(1, interrupts.Nmis);
        BbcMicroBusSnapshot snapshot = b.CaptureState();
        Assert.Equal(0x7e, b.Read((ushort)0xfea2));
        b.RestoreState(snapshot);
        Assert.Equal(0x7e, b.Read((ushort)0xfea2));
        Assert.Equal(2, b.Read((ushort)0xfe18));
        a.ConnectEconet(null); b.ConnectEconet(null);
    }

    private sealed class InterruptCounter : IInterruptible
    {
        public int Nmis { get; private set; }
        public void SetIrq(bool asserted) { }
        public void RaiseNmi() => Nmis++;
    }

    [Fact]
    public void ClockedHdlcFrameRaisesReceiveIrqAndChecksCrc()
    {
        BbcEconetNetwork network = new();
        BbcMc6854 sender = new(), receiver = new();
        network.Connect(sender); network.Connect(receiver);
        sender.Write(0, 0x40); // release transmitter, hold receiver reset
        receiver.Write(0, 0x82); // release receiver with IRQ enabled
        sender.Write(2, 0x55);
        sender.Write(3, 0xff); // last byte
        for (int i = 0; i < 80; i++) network.Clock();
        Assert.Equal(0x20, receiver.Read(1) & 0x20); // no clock
        network.ClockEnabled = true;
        List<byte> data = [];
        bool irq = false, valid = false;
        for (int i = 0; i < 100; i++)
        {
            network.Clock();
            irq |= receiver.Irq;
            if ((receiver.Read(1) & 2) != 0) valid = true;
            if ((receiver.Read(0) & 1) != 0) data.Add(receiver.Read(2));
        }
        Assert.True(irq);
        Assert.True(valid);
        Assert.Collection(data, b => Assert.Equal(0x55, b), b => Assert.Equal(0xff, b));
    }

    [Fact]
    public void MidFrameStateCanBeRestored()
    {
        BbcEconetNetwork network = new() { ClockEnabled = true };
        BbcMc6854 sender = new(), receiver = new();
        network.Connect(sender); network.Connect(receiver);
        sender.Write(0, 0x40); receiver.Write(0, 0x80);
        sender.Write(3, 0x7e);
        for (int i = 0; i < 12; i++) network.Clock();
        BbcMc6854State tx = sender.Capture(), rx = receiver.Capture();
        for (int i = 0; i < 60; i++) network.Clock();
        Assert.Equal(0x7e, receiver.Read(2));
        sender.Restore(tx); receiver.Restore(rx);
        for (int i = 0; i < 60; i++) network.Clock();
        Assert.Equal(0x7e, receiver.Read(2));
    }
}
