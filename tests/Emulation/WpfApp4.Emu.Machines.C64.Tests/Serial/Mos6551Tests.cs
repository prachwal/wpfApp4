using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Machines.Serial;
using Xunit;

namespace WpfApp4.Emu.Machines.C64.Tests.Serial;

public sealed class Mos6551Tests
{
    private const int Clock = 1_000_000;
    private static readonly SerialDeviceLines AllActive = new(true, true, true, false);

    private static Mos6551 Chip(int multiplier = 1)
    {
        var chip = new Mos6551(new SerialHostEndpoint(), Clock, multiplier) { FarSettings = new SerialLineSettings(9600) };
        chip.SetDeviceLines(AllActive);
        chip.Write(3, 0x1E); // internal clock, 9600, 8N1
        chip.Write(2, 0x0B); // DTR, receiver IRQ off, RTS active
        return chip;
    }

    private static void Run(Mos6551 chip, int cycles)
    {
        for (var i = 0; i < cycles; i += 4) chip.Advance(4);
    }

    [Fact]
    public void ControlAndCommand_GiveTheLineSettings()
    {
        var chip = Chip();
        Assert.Equal(new SerialLineSettings(9600), chip.ChipSettings);

        chip.Write(3, 0xB8); // 2 stop bits, 7 data bits, internal clock, 1200
        chip.Write(2, 0x6B); // parity enabled, 011 = even
        Assert.Equal(new SerialLineSettings(1200, 7, SerialParity.Even, 2), chip.ChipSettings);

        chip.Write(3, 0x10);
        Assert.Null(chip.ChipSettings); // 16x external clock: no internal rate
        Assert.Equal(19200 * 2, ChipAt(0x1F, 2).ChipSettings!.Baud);

        static Mos6551 ChipAt(byte control, int multiplier)
        {
            var other = Chip(multiplier);
            other.Write(3, control);
            return other;
        }
    }

    [Fact]
    public void NoClock_NeverTransmits_AndDoesNotThrow()
    {
        var chip = Chip();
        var sent = 0;
        chip.FarReceived += _ => sent++;
        chip.Write(3, 0x00);

        chip.Write(0, 1);
        Assert.True(chip.TrySendToComputer(2));
        Run(chip, 100_000);

        Assert.Equal(0, sent);
        Assert.Equal(0, chip.Read(1) & 0x08);
    }

    [Fact]
    public void Transmit_ReachesTheFarEnd_AndEmptyFlagFollows()
    {
        var chip = Chip();
        var got = new List<SerialByte>();
        chip.FarReceived += got.Add;

        chip.Write(0, 0x41);
        Assert.Equal(0, chip.Read(1) & 0x10);
        Run(chip, 4);
        Assert.Equal(0x10, chip.Read(1) & 0x10);
        Run(chip, 2_000);

        Assert.Equal(new SerialByte(0x41, false, false), Assert.Single(got));
    }

    [Fact]
    public void InactiveCts_StopsTheTransmitter()
    {
        var chip = Chip();
        var sent = 0;
        chip.FarReceived += _ => sent++;
        chip.SetDeviceLines(AllActive with { Cts = false });

        chip.Write(0, 0x41);
        Run(chip, 5_000);
        Assert.Equal(0, sent);
        Assert.Equal(0, chip.Read(1) & 0x10);

        chip.SetDeviceLines(AllActive);
        Run(chip, 5_000);
        Assert.Equal(1, sent);
    }

    [Fact]
    public void EmptyTransmitHolding_ReportsEmpty_EvenWhenCtsIsOff()
    {
        // Data sheet: TDRE is 1 whenever the transmit register is empty; CTS only gates the transmitter.
        var chip = Chip();
        chip.Write(0, 0x41);
        Run(chip, 2_000);

        chip.SetDeviceLines(AllActive with { Cts = false });

        Assert.Equal(0x10, chip.Read(1) & 0x10);
    }

    [Fact]
    public void StatusShowsDcdInBit5AndDsrInBit6_ActiveIsZero()
    {
        var chip = Chip();
        chip.SetDeviceLines(new SerialDeviceLines(true, Dsr: true, Dcd: false, false));
        Assert.Equal(0x20, chip.Read(1) & 0x60);
        chip.SetDeviceLines(new SerialDeviceLines(true, Dsr: false, Dcd: true, false));
        Assert.Equal(0x40, chip.Read(1) & 0x60);

        chip.SwapDcdDsr = true;
        Assert.Equal(0x20, chip.Read(1) & 0x60);
    }

    [Fact]
    public void ChangeOfDcd_RaisesIrq_OnlyWithDtr_AndStatusReadClearsIt()
    {
        var chip = Chip();
        _ = chip.Read(1);
        chip.SetDeviceLines(AllActive with { Dcd = false });
        Assert.True(chip.Irq);
        Assert.Equal(0x80, chip.Read(1) & 0x80);
        Assert.False(chip.Irq);

        chip.Write(2, 0x00);
        chip.SetDeviceLines(AllActive);
        Assert.False(chip.Irq);
    }

    [Fact]
    public void Receive_SetsFullAndIrq_AndASecondByteOverruns()
    {
        var chip = Chip();
        chip.Write(2, 0x09); // DTR, receiver IRQ enabled, RTS active
        _ = chip.Read(1);

        Assert.True(chip.TrySendToComputer(0x42));
        Assert.True(chip.TrySendToComputer(0x43));
        Run(chip, 5_000);

        Assert.True(chip.Irq);
        Assert.Equal(0x0C, chip.Read(1) & 0x0C); // full and overrun
        Assert.Equal(0x42, chip.Read(0));
        Assert.Equal(0, chip.Read(1) & 0x0C);
    }

    [Fact]
    public void WithoutDtr_NothingIsReceived()
    {
        var chip = Chip();
        chip.Write(2, 0x00);

        Assert.True(chip.TrySendToComputer(0x42));
        Run(chip, 5_000);
        chip.Write(2, 0x0B);
        Run(chip, 5_000);

        Assert.Equal(0, chip.Read(1) & 0x08);
    }

    [Fact]
    public void WrongFarSettings_GarbleBothWays()
    {
        var chip = Chip();
        chip.FarSettings = new SerialLineSettings(1200);
        var got = new List<SerialByte>();
        chip.FarReceived += got.Add;

        chip.Write(0, 0x41);
        Run(chip, 3_000);
        Assert.True(chip.TrySendToComputer(0x41));
        Run(chip, 20_000);

        Assert.NotEqual(0x41, Assert.Single(got).Value);
        Assert.NotEqual(0x41, chip.Read(0));
    }

    [Fact]
    public void RtsAndDtr_FollowTheCommandRegister_AndHonorRtsHoldsTheQueue()
    {
        var chip = Chip();
        Assert.Equal(new SerialControlLines(true, true), chip.ComputerLines);
        chip.Write(2, 0x03); // transmitter control 00: RTS inactive
        Assert.Equal(new SerialControlLines(true, false), chip.ComputerLines);

        chip.HonorRts = true;
        Assert.True(chip.TrySendToComputer(0x42));
        Run(chip, 5_000);
        Assert.Equal(0, chip.Read(1) & 0x08);

        chip.Write(2, 0x0B);
        Run(chip, 5_000);
        Assert.Equal(0x42, chip.Read(0));
    }

    [Fact]
    public void Queue_IsBounded()
    {
        var chip = Chip();
        var accepted = 0;
        while (accepted < 10_000 && chip.TrySendToComputer(0)) accepted++;

        Assert.Equal(Mos6551.QueueCapacity, accepted);
        chip.DiscardPending();
        Assert.True(chip.TrySendToComputer(0));
    }

    [Fact]
    public void ProgrammedReset_KeepsControl_AndSetsCommandBits4To0()
    {
        var chip = Chip();
        chip.Write(2, 0xEB);

        chip.Write(1, 0x00);

        Assert.Equal(0x1E, chip.Read(3));
        Assert.Equal(0xE2, chip.Read(2));
    }

    [Fact]
    public void EchoMode_SendsReceivedBytesBack()
    {
        var chip = Chip();
        var got = new List<SerialByte>();
        chip.FarReceived += got.Add;
        chip.Write(2, 0x13); // DTR, echo, transmitter control 00

        Assert.True(chip.TrySendToComputer(0x5A));
        Run(chip, 5_000);

        Assert.Equal(0x5A, Assert.Single(got).Value);
        Assert.Equal(0x5A, chip.Read(0));
    }

    [Fact]
    public void WirePlug_ReturnsTransmittedBytes_WhateverTheFarSettings()
    {
        var chip = Chip();
        chip.FarSettings = new SerialLineSettings(300, 7, SerialParity.Odd);
        chip.WirePlug = true;

        chip.Write(0, 0xC5);
        Run(chip, 6_000);

        Assert.Equal(0xC5, chip.Read(0));
    }

    [Fact]
    public void State_RoundTrips()
    {
        var chip = Chip();
        chip.Write(0, 0x41);
        var copy = Chip();

        copy.RestoreState(chip.CaptureState());

        Assert.Equal(chip.CaptureState(), copy.CaptureState());
    }
}
