using WpfApp4.Emu.Abstractions;
using Xunit;

namespace WpfApp4.Emu.Machines.Atari800.Tests;

public sealed class Atari800SioSerialTests
{
    [Fact]
    public void SioSerialLines_ReflectPokeyAndPiaControlState()
    {
        var osRom = new byte[16384];
        var basicRom = new byte[8192];
        var machine = Atari800Machine.Create(Atari800Profile.Atari800XlNtsc, osRom, basicRom);
        var bus = (Atari800Bus)machine.Devices["bus"];

        bus.SetSioDataIn(false);
        Assert.False(bus.SioDataIn);
        bus.SetSioDataIn(true);
        Assert.True(bus.SioDataIn);

        bus.SetSioClockIn(false);
        Assert.False(bus.SioClockIn);

        // Enable PIA CA1/CB1 interrupts and pulse PROCEED (CA1) / INTERRUPT (CB1) low.
        bus.Write(0xD302, 0x01); // PACTL bit 0 = CA1 IRQ enable (negative edge)
        bus.Write(0xD303, 0x01); // PBCTL bit 0 = CB1 IRQ enable (negative edge)
        bus.SetSioProceedIn(true);
        bus.SetSioInterruptIn(true);
        Assert.False(bus.IrqAsserted);

        bus.SetSioProceedIn(false);
        Assert.True(bus.Pia.IrqA);
        Assert.True(bus.IrqAsserted);
        _ = bus.Read(0xD300); // clears Pia.IrqA

        bus.SetSioInterruptIn(false);
        Assert.True(bus.Pia.IrqB);
        Assert.True(bus.IrqAsserted);
    }
}
