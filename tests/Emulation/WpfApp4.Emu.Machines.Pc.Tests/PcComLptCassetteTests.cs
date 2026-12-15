using FluentAssertions;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>COM1 with the Microsoft mouse, LPT1 printer and cassette port: wiring through the bus and the port quirks.</summary>
public sealed class PcComLptCassetteTests
{
    private static BuiltMachine Build(PcHardware hardware)
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4); // HLT
        var profile = new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []);
        return PcMachine.Create(profile, bios, hardware);
    }

    [Fact]
    public void Com1_IsMappedAt3F8_AndReportsTransmitterEmpty()
    {
        var bus = (PcBus)Build(new PcHardware(Com1: true)).Machine.Bus;

        bus.Com1.Should().NotBeNull();
        bus.In(0x3FD).Should().Be(0x60, "THRE and TEMT are set after reset");
    }

    [Fact]
    public void WithoutCom1_The3F8Ports_ReadFF()
    {
        var bus = (PcBus)Build(new PcHardware()).Machine.Bus;

        bus.In(0x3FD).Should().Be(0xFF);
        bus.Com1.Should().BeNull();
    }

    [Fact]
    public void SerialDevices_ExposeTheirPorts_ForTheSession()
    {
        var plainCom1 = Build(new PcHardware(Com1: true));
        plainCom1.Devices.Should().ContainKey("serial-line").WhoseValue.Should().BeSameAs(plainCom1.Devices["com1"]);

        var mouseOnlyCom1 = Build(new PcHardware(Com1: true, SerialMouse: true));
        mouseOnlyCom1.Devices.Should().ContainKey("com1");
        mouseOnlyCom1.Devices.Should().ContainKey("serial-mouse");
        mouseOnlyCom1.Devices.Should().NotContainKey("serial-line");

        var mouseCom1CableCom2 = Build(new PcHardware(Com1: true, Com2: true, SerialMouse: true));
        mouseCom1CableCom2.Devices.Should().ContainKey("com1");
        mouseCom1CableCom2.Devices.Should().ContainKey("com2");
        mouseCom1CableCom2.Devices.Should().ContainKey("serial-mouse");
        mouseCom1CableCom2.Devices.Should().ContainKey("serial-line").WhoseValue.Should().BeSameAs(mouseCom1CableCom2.Devices["com2"]);
    }

    [Fact]
    public void Com2_OnPcBus_WorksIndependentlyOfCom1_AndFiresIrq3()
    {
        var built = Build(new PcHardware(Com1: true, Com2: true, SerialMouse: true));
        var bus = (PcBus)built.Machine.Bus;

        bus.Com2.Should().NotBeNull();
        bus.Out(0x3FF, 0x11);
        bus.Out(0x2FF, 0x22);
        bus.In(0x3FF).Should().Be(0x11);
        bus.In(0x2FF).Should().Be(0x22);

        bus.Out(0x2FC, 0x08); // MCR OUT2
        bus.Out(0x2F9, 0x02); // IER THRE
        bus.Out(0x20, 0x0A);  // OCW3 read IRR
        (bus.In(0x20) & (1 << PcBus.Com2Irq)).Should().NotBe(0);
    }

    [Fact]
    public void SerialMouse_NeedsCom1()
    {
        var act = () => Build(new PcHardware(SerialMouse: true));

        act.Should().Throw<ArgumentException>().WithMessage("*COM1*");
    }

    [Fact]
    public void SerialMouse_SendsIdentificationAndPacket_ThroughCom1()
    {
        var built = Build(new PcHardware(Com1: true, SerialMouse: true));
        var bus = (PcBus)built.Machine.Bus;
        var mouse = (WpfApp4.Emu.Devices.Pc.MicrosoftSerialMouse)built.Devices["serial-mouse"];

        // The program sets 1200 baud 7N1, raises DTR and RTS (powers the mouse) and enables nothing.
        bus.Out(0x3FB, 0x80);
        bus.Out(0x3F8, 96);
        bus.Out(0x3F9, 0);
        bus.Out(0x3FB, 0x02);
        bus.Out(0x3FC, 0x03);
        mouse.Move(5, -3);
        mouse.SetButtons(left: true, right: false);

        var received = new List<byte>();
        for (long done = 0; done < 600_000; done += 100)
        {
            bus.Advance(100);
            if ((bus.In(0x3FD) & 0x01) != 0) received.Add(bus.In(0x3F8));
        }

        received.Should().Equal((byte)'M', 0x6C, 0x05, 0x3D);
    }

    [Fact]
    public void LptPrinter_PrintsEachStrobedByte_IntoTheHostCapture()
    {
        var bus = (PcBus)Build(new PcHardware(LptPrinter: true)).Machine.Bus;
        var capture = new PrintCapture();
        bus.LptPrinter!.CaptureBuffer = capture;

        bus.Out(0x378, 0x41);
        bus.Out(0x37A, 0x0D); // strobe high
        bus.Out(0x37A, 0x0C); // strobe falls: the printer takes the byte

        capture.ToArray().Should().Equal(0x41);
    }

    [Fact]
    public void LptPrinter_And_Covox_ShareOnePort_SoItRefusesBoth()
    {
        var act = () => Build(new PcHardware(Covox: true, LptPrinter: true));

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Cassette_MotorFollowsPb3OfPort61h()
    {
        var bus = (PcBus)Build(new PcHardware(Cassette: true)).Machine.Bus;
        bus.Cassette.Should().NotBeNull();

        bus.Out(0x61, 0x08);
        bus.Cassette!.MotorOn.Should().BeFalse("PB3 high = motor off");

        bus.Out(0x61, 0x00);
        bus.Cassette.MotorOn.Should().BeTrue("PB3 low = motor on");
    }

    [Fact]
    public void Com1_And_Cassette_SupportStateSaving()
    {
        var bus = (PcBus)Build(new PcHardware(Com1: true, Cassette: true)).Machine.Bus;

        bus.SaveStateSupported.Should().BeTrue();
        bus.CaptureState().Cassette.Should().NotBeNull();
    }
}
