using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Machines.Pet;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pet.Tests;

public sealed class PetCassetteAndUserPortTests
{
    private static BuiltMachine BuildMachine()
    {
        var roms = new PetRomSet(new byte[0x2000], new byte[0x800], new byte[0x1000], new byte[0x800]);
        return PetMachine.Create(PetModel.Pet2001ThirtyTwo, roms);
    }

    [Fact]
    public void CassettePorts_ShouldDrivePiaAndViaInputLinesAndMotors()
    {
        var built = BuildMachine();
        var bus = (PetBus)built.Machine.Bus;
        var cassette1 = (CassetteDeck)built.Devices["cassette"];
        var cassette2 = (CassetteDeck)built.Devices["cassette2"];

        bus.Write(0xE813, 0x34); // CB2 output, low = cassette 1 motor on
        cassette1.MotorOn.Should().BeTrue();
        bus.Write(0xE811, 0x06); // PIA1 port A data + rising CA1 IRQ edge
        (bus.Read(0xE810) & 0x10).Should().NotBe(0);
        bus.SetCassette1Read(true);
        (bus.Pia1.Read(1) & 0x80).Should().NotBe(0, "CA1 receives cassette 1 read edges");

        bus.Write(0xE842, 0x10); // PB4 output
        bus.Write(0xE840, 0x00); // active-low motor 2
        cassette2.MotorOn.Should().BeTrue();
        bus.Via.Write(12, 0x10); // CB1 interrupt on rising edge
        bus.SetCassette2Read(false);
        bus.SetCassette2Read(true);
        (bus.Via.Read(13) & 0x10).Should().NotBe(0, "CB1 receives cassette 2 read edges");
    }

    [Fact]
    public void UserPort_ShouldMapViaPortAAndCb1Cb2()
    {
        var built = BuildMachine();
        var bus = (PetBus)built.Machine.Bus;
        var userPort = Assert.IsType<PetUserPort>(built.Devices["userport"]);

        bus.Via.Write(3, 0xFF);
        bus.Via.Write(15, 0xA5);
        userPort.PortBPins.Should().Be(0xA5);

        bus.Via.Write(3, 0x00);
        userPort.SetPortBInput(0x5A);
        userPort.PortBPins.Should().Be(0x5A);

        userPort.SetFlag2Input(false);
        bus.Via.SetCb1(false);
        userPort.Flag2PinHigh.Should().BeFalse();
        userPort.SetPa2Input(false);
        userPort.Pa2PinHigh.Should().BeFalse();
    }

    [Fact]
    public void Cassette_ShouldPlayTapFluxPulseIntoPia1Ca1()
    {
        var built = BuildMachine();
        var bus = (PetBus)built.Machine.Bus;
        var cassette = (CassetteDeck)built.Devices["cassette"];
        var path = Path.Combine(Path.GetTempPath(), $"pet-cassette-{Guid.NewGuid():N}.tap");
        try
        {
            File.WriteAllBytes(path, TapDeckBase.CreateTap([100, 200], c16: false));
            cassette.Insert(path, writable: false);
            bus.Write(0xE813, 0x34);
            bus.Write(0xE811, 0x00); // PIA1 CA1 interrupt on falling edge
            cassette.Play();
            cassette.Advance(100);

            (bus.Pia1.Read(1) & 0x80).Should().NotBe(0, "each TAP pulse is a falling-edge flux event on CA1");
        }
        finally
        {
            cassette.Stop();
            cassette.Eject();
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Speaker_ShouldProduceSamplesFromViaCb2()
    {
        var built = BuildMachine();
        var bus = (PetBus)built.Machine.Bus;
        bus.Via.Write(12, 0xE0); // CB2 manual high
        Assert.IsType<PetSpeaker>(built.Devices["speaker"]).Advance(100_000);
        Span<short> samples = stackalloc short[8];

        var count = bus.Speaker.ReadSamples(samples);

        count.Should().BeGreaterThan(0);
        Assert.Contains(samples.ToArray(), sample => sample != 0);
    }
}
