using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Svi;
using Xunit;

namespace WpfApp4.Emu.Machines.Svi.Tests;

public sealed class Svi701ModemTests
{
    private sealed class InterruptProbe : IInterruptible
    {
        public bool Asserted { get; private set; }
        public void SetIrq(bool asserted) => Asserted = asserted;
        public void RaiseNmi() { }
    }

    [Fact]
    public void DivisorAndInterruptUseModemWiring()
    {
        int interrupts = 0;
        Svi701Modem modem = new(() => interrupts++);
        modem.Out(0x23, 0x83);
        modem.Out(0x20, 52);
        modem.Out(0x21, 0);
        modem.Out(0x23, 0x03);
        Assert.Equal(3, modem.In(0x23));
        Assert.Equal(52, ReadDivisor(modem));
        modem.Out(0x21, 0x02);
        Assert.True(modem.InterruptActive);
        Assert.Equal(1, interrupts);
        Assert.Equal(0x02, modem.In(0x22));
        Assert.False(modem.InterruptActive);
        Assert.False(modem.OffHook);
        modem.Out(0x24, 1);
        Assert.True(modem.OffHook);
        modem.SetTelephoneSignals(true, true);
        Assert.Equal(0x60, modem.In(0x26) & 0xF0);
        modem.Reset();
        Assert.False(modem.OffHook);
        Assert.Equal(0, modem.In(0x26) & 0xF0);
    }

    private static int ReadDivisor(Svi701Modem modem)
    {
        modem.Out(0x23, 0x83);
        int divisor = modem.In(0x20);
        modem.Out(0x23, 0x03);
        return divisor;
    }

    [Fact]
    public void BusMapsCardsSeparatelyAndRestoresModem()
    {
        SviBus bus = new();
        bus.Out(0x23, 3);
        Assert.Equal(0xFF, bus.In(0x23));
        bus.SetModemEnabled(true);
        bus.SerialEnabled = true;
        bus.Out(0x23, 3);
        bus.Out(0x2B, 7);
        Assert.Equal(3, bus.In(0x23));
        Assert.Equal(7, bus.In(0x2B));
        bus.Out(0x24, 1);
        SviBusSnapshot state = bus.CaptureState();
        bus.SetModemEnabled(false);
        Assert.Equal(0xFF, bus.In(0x23));
        bus.RestoreState(state);
        Assert.True(bus.ModemEnabled);
        Assert.True(bus.Modem.OffHook);
        Assert.Equal(3, bus.In(0x23));
        Assert.Equal(7, bus.In(0x2B));
    }

    [Fact]
    public void BusDrivesAndClearsModemInterruptWithoutOut2()
    {
        SviBus bus = new();
        InterruptProbe cpu = new();
        bus.AttachCpu(cpu);
        bus.SetModemEnabled(true);
        bus.Out(0x21, 2);
        Assert.True(cpu.Asserted);
        Assert.Equal(2, bus.In(0x22));
        Assert.False(cpu.Asserted);
    }

    [Fact]
    public void TransfersBytesAndRestoresInFlightState()
    {
        Svi701Modem modem = new(() => { });
        modem.SerialPort.FarSettings = new SerialLineSettings(1201);
        modem.Out(0x23, 0x83);
        modem.Out(0x20, 52);
        modem.Out(0x21, 0);
        modem.Out(0x23, 0x03);
        List<byte> sent = [];
        modem.SerialPort.FarReceived += value => sent.Add(value.Value);
        modem.Out(0x20, 0x41);
        modem.Advance(1);
        Svi701ModemState state = modem.CaptureState();
        modem.Advance(100_000);
        Assert.Equal(0x41, Assert.Single(sent));
        modem.RestoreState(state);
        modem.Advance(100_000);
        Assert.Single(sent); // Restoring an already delivered frame must not deliver it twice.
        Assert.True(modem.SerialPort.TrySendToComputer(0x5A));
        modem.Advance(1);
        modem.Advance(100_000);
        Assert.Equal(1, modem.In(0x25) & 1);
        Assert.Equal(0x5A, modem.In(0x20));
        Assert.Equal(0, modem.In(0x25) & 1);
    }
}
