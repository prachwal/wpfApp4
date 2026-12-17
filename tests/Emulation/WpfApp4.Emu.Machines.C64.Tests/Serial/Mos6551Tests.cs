using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;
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
    public void ChangeOfDcdOrDsr_RaisesIrq_OnlyWithDtrAndReceiverIrqEnabled_AndStatusReadClearsIt()
    {
        var chip = Chip();
        chip.Write(2, 0x09); // DTR on, receiver IRQ enabled (IRD = 0)
        _ = chip.Read(1);

        chip.SetDeviceLines(AllActive with { Dcd = false });
        Assert.True(chip.Irq);
        Assert.Equal(0x80, chip.Read(1) & 0x80);
        Assert.False(chip.Irq);

        chip.SetDeviceLines(AllActive);
        Assert.True(chip.Irq);
        _ = chip.Read(1);

        chip.SetDeviceLines(AllActive with { Dsr = false });
        Assert.True(chip.Irq);
        _ = chip.Read(1);
        Assert.False(chip.Irq);

        chip.SetDeviceLines(AllActive);
        Assert.True(chip.Irq);
        _ = chip.Read(1);

        // IRD = 1 (receiver IRQ disabled): the change is not an interrupt.
        chip.Write(2, 0x0B);
        _ = chip.Read(1);
        chip.SetDeviceLines(AllActive with { Dcd = false });
        Assert.False(chip.Irq);
        chip.SetDeviceLines(AllActive);
        chip.SetDeviceLines(AllActive with { Dsr = false });
        Assert.False(chip.Irq);
        chip.SetDeviceLines(AllActive);

        // DTR off: no interrupt either, even with the receiver interrupt enabled.
        chip.Write(2, 0x08);
        _ = chip.Read(1);
        chip.SetDeviceLines(AllActive with { Dcd = false });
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
    public void TransmitIrq_RecursOncePerCharacterTime_WhileIdle()
    {
        var chip = Chip();
        chip.Write(2, 0x07); // DTR, transmit IRQ enabled (bits 3-2 = 01), receiver IRQ off
        _ = chip.Read(1);
        Assert.False(chip.Irq);

        Run(chip, 1_042); // one frame at 9600 8N1
        Assert.True(chip.Irq);
        _ = chip.Read(1);
        Assert.False(chip.Irq);

        Run(chip, 1_042);
        Assert.True(chip.Irq);
    }

    [Fact]
    public void TransmitIrq_IsHeldWhileCtsIsInactive()
    {
        var chip = Chip();
        chip.SetDeviceLines(AllActive with { Cts = false });
        chip.Write(2, 0x07);
        Assert.False(chip.Irq);

        Run(chip, 2_100);
        Assert.False(chip.Irq);

        chip.SetDeviceLines(AllActive);
        Run(chip, 1_042);
        Assert.True(chip.Irq);
    }

    [Fact]
    public void SaveState_KeepsBothTransmitBytes_AndTheReceiveInFlight()
    {
        var chip = Chip();
        chip.Write(0, 0x41);
        Run(chip, 4); // 0x41 is shifting
        chip.Write(0, 0x42); // 0x42 waits in the holding register
        chip.TrySendToComputer(0x55);
        Run(chip, 500); // 0x55 is being received

        var copy = Chip();
        copy.RestoreState(chip.CaptureState());
        var farA = new List<SerialByte>();
        var farB = new List<SerialByte>();
        chip.FarReceived += farA.Add;
        copy.FarReceived += farB.Add;
        Run(chip, 5_000);
        Run(copy, 5_000);

        Assert.Equal(new[] { new SerialByte(0x41, false, false), new SerialByte(0x42, false, false) }, farA);
        Assert.Equal(farA, farB);
        Assert.Equal(0x55, chip.Read(0));
        Assert.Equal(0x55, copy.Read(0));
    }

    [Fact]
    public void SaveState_RemembersThatAReceivedByteCameFromTheEndpoint()
    {
        var endpoint = new SerialHostEndpoint();
        var chip = new Mos6551(endpoint, Clock) { FarSettings = new SerialLineSettings(1200) };
        chip.SetDeviceLines(AllActive);
        chip.Write(3, 0x1E);
        chip.Write(2, 0x0B);
        endpoint.TryEnqueueInput(0x55);
        Run(chip, 500); // the byte is in flight; its format is the chip's own 9600 8N1

        var copy = new Mos6551(new SerialHostEndpoint(), Clock) { FarSettings = new SerialLineSettings(1200) };
        copy.SetDeviceLines(AllActive);
        copy.RestoreState(chip.CaptureState());
        Run(copy, 2_000);

        Assert.Equal(0x55, copy.Read(0));
    }

    [Fact]
    public void MidFrameReconfiguration_DoesNotChangeATransmittedByte()
    {
        var chip = Chip();
        var got = new List<SerialByte>();
        chip.FarReceived += got.Add;
        chip.Write(0, 0x41);
        Run(chip, 4);

        chip.Write(3, 0x00); // external clock: no internal rate
        chip.Write(2, 0x6B); // parity even
        Run(chip, 2_000);

        Assert.Equal(new SerialByte(0x41, false, false), Assert.Single(got));
    }

    [Fact]
    public void MidFrameReconfiguration_DoesNotChangeAReceivedByte()
    {
        var chip = Chip();
        chip.TrySendToComputer(0x41);
        Run(chip, 500);

        chip.Write(3, 0x00);
        chip.Write(2, 0x6B);
        Run(chip, 2_000);

        Assert.Equal(0x41, chip.Read(0));
        Assert.Equal(0, chip.Read(1) & 0x03);
    }

    [Theory]
    [InlineData(0xAB, SerialParity.Even)] // mark parity, far end sends even
    [InlineData(0xEB, SerialParity.Odd)] // space parity, far end sends odd
    public void MarkAndSpaceParity_NeverFlagAParityError(int command, SerialParity farParity)
    {
        var chip = Chip();
        chip.Write(2, (byte)command);
        chip.FarSettings = new SerialLineSettings(9600, 8, farParity);
        chip.TrySendToComputer(0x41);
        Run(chip, 2_000);

        Assert.Equal(0, chip.Read(1) & 0x01);
    }

    [Fact]
    public void CheckedParity_StillFlagsAMismatch()
    {
        var chip = Chip();
        chip.Write(2, 0x6B); // even parity checked
        chip.FarSettings = new SerialLineSettings(9600, 8, SerialParity.Odd);
        chip.TrySendToComputer(0x41);
        Run(chip, 2_000);

        Assert.Equal(0x01, chip.Read(1) & 0x01);
    }

    [Fact]
    public void EchoMode_RtsIsActive_SoAQueuedByteIsDelivered()
    {
        var chip = Chip();
        chip.Write(2, 0x13); // echo, transmitter control 00 (RTS would be inactive without echo)
        chip.HonorRts = true;
        chip.TrySendToComputer(0x5A);
        Run(chip, 5_000);

        Assert.Equal(0x5A, chip.Read(0));
    }

    [Fact]
    public void OlderState_WithAByteShifting_SendsThatByte()
    {
        // A state saved before ShiftData existed: the shifting byte is in TransmitData, and TransmitOwn is absent.
        var old = new Mos6551State(0, 0x0B, 0x1E, 0, 0x41, false, false, false, false, false, false, false, false, false, 500, 0);
        var chip = new Mos6551(new SerialHostEndpoint(), Clock) { FarSettings = new SerialLineSettings(9600) };
        chip.SetDeviceLines(AllActive);
        var got = new List<SerialByte>();
        chip.FarReceived += got.Add;

        chip.RestoreState(old);
        Run(chip, 2_500);

        Assert.Equal(new SerialByte(0x41, false, false), Assert.Single(got));
    }

    [Fact]
    public void OlderState_WithAByteHeldAndNoClock_SendsItOnceAClockIsSet()
    {
        // The old chip kept TransmitEmpty false with no frame running; the byte stays held until a clock is chosen.
        var old = new Mos6551State(0, 0x0B, 0x00, 0, 0x41, false, false, false, false, false, false, false, false, false, 0, 0);
        var chip = new Mos6551(new SerialHostEndpoint(), Clock) { FarSettings = new SerialLineSettings(9600) };
        chip.SetDeviceLines(AllActive);
        var got = new List<SerialByte>();
        chip.FarReceived += got.Add;

        chip.RestoreState(old);
        Run(chip, 2_500);
        Assert.Empty(got);

        chip.Write(3, 0x1E);
        Run(chip, 2_500);

        Assert.Equal(new SerialByte(0x41, false, false), Assert.Single(got));
    }

    [Fact]
    public void OlderState_WithAByteArriving_DeliversTheByteKeptInData()
    {
        // The old chip held the arriving byte in Data while Receiving; older states have no Arriving field.
        var old = new Mos6551State(0x42, 0x0B, 0x1E, 0, 0, false, true, false, false, false, false, false, false, true, 0, 300);
        var chip = new Mos6551(new SerialHostEndpoint(), Clock) { FarSettings = new SerialLineSettings(9600) };
        chip.SetDeviceLines(AllActive);

        chip.RestoreState(old);
        Run(chip, 1_000);

        Assert.Equal(0x42, chip.Read(0));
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

    /// <summary>A hand-made state can carry line settings no chip can run; restoring one must not throw on the emulation thread.</summary>
    [Theory]
    [InlineData("TransmitOwn", 0, 8)]
    [InlineData("ReceiveOwn", 0, 8)]
    [InlineData("TransmitFar", 0, 8)]
    [InlineData("ReceiveFar", 0, 8)]
    [InlineData("ReceiveOwn", 9600, 0)]
    [InlineData("TransmitFar", 9600, 12)]
    public void RestoredInvalidLineSettings_DoNotThrowWhileAFrameIsInFlight(string field, int baud, int dataBits)
    {
        var chip = Chip();
        chip.Write(0, 0x41);
        Run(chip, 4); // 0x41 is shifting
        chip.TrySendToComputer(0x55);
        Run(chip, 500); // 0x55 is being received
        var source = chip.CaptureState();
        var bad = new SerialLineSettings(baud, dataBits);
        var changed = field switch
        {
            "TransmitOwn" => source with { TransmitOwn = bad },
            "ReceiveOwn" => source with { ReceiveOwn = bad },
            "TransmitFar" => source with { TransmitFar = bad },
            _ => source with { ReceiveFar = bad },
        };
        var state = changed with { Command = (byte)(changed.Command | 0x10) }; // echo: the far settings also time the echoed byte

        var copy = Chip();
        copy.RestoreState(state);
        copy.FarReceived += _ => { }; // the far end's view of a transmitted byte is only computed when someone listens
        copy.TrySendToComputer(0x33); // a new incoming frame is timed with the far settings

        var error = Record.Exception(() => Run(copy, 50_000));
        Assert.Null(error);
    }

    [Fact]
    public void IdleChip_WithInterruptsEnabled_DoesNotAllocatePerCycle()
    {
        // DTR on, receiver and transmitter interrupts on, CTS active and nothing to send: only the idle IRQ fires.
        var chip = Chip(multiplier: 2);
        chip.Write(3, 0x1F);
        chip.Write(2, 0x05);
        chip.Advance(1_000); // warm up

        // A runtime event (tiering, a GC, another thread) can allocate inside one window; a real per-cycle allocation shows in all of them.
        var smallest = long.MaxValue;
        for (var window = 0; window < 5; window++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100_000; i++) chip.Advance(1);
            smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.True(smallest < 1_024, $"idle cycles allocated at least {smallest} bytes in every window");
    }

    [Fact]
    public void ProgrammedReset_ClearsOnlyOverrun_NotTheInterruptLatch()
    {
        var chip = Chip();
        chip.Write(2, 0x09); // DTR on, receiver interrupt on
        Assert.True(chip.TrySendToComputer(0x42));
        Run(chip, 2_000);
        Assert.True(chip.Irq);

        chip.Write(1, 0x00);

        Assert.True(chip.Irq);
    }

    [Fact]
    public void FarSettings_RefusesABaudRateOfZero()
    {
        var chip = Chip();

        Assert.Throws<ArgumentOutOfRangeException>(() => chip.FarSettings = new SerialLineSettings(0));
    }

    [Fact]
    public void EnhancedBaud_IsPartOfTheSavedState()
    {
        var chip = Chip();
        chip.EnhancedBaud = 230_400;

        var copy = new Mos6551(new SerialHostEndpoint(), Clock);
        copy.RestoreState(chip.CaptureState());

        Assert.Equal(230_400, copy.ChipSettings?.Baud);
    }

    [Fact]
    public void TransmitInterrupt_IsNotRaisedByACommandWriteWithoutAClock()
    {
        var chip = new Mos6551(new SerialHostEndpoint(), Clock);
        chip.SetDeviceLines(AllActive);

        chip.Write(2, 0x05); // DTR on, transmitter interrupt enabled, control 0: no clock

        Assert.False(chip.Irq);
    }

    [Fact]
    public void EchoedByte_IsAlsoOutputOnTheByteEndpoint()
    {
        var endpoint = new SerialHostEndpoint();
        var output = new List<byte>();
        endpoint.OutputByte += output.Add;
        var chip = new Mos6551(endpoint, Clock) { FarSettings = new SerialLineSettings(9600) };
        chip.SetDeviceLines(AllActive);
        chip.Write(3, 0x1E); // internal clock, 9600
        chip.Write(2, 0x1B); // echo on, DTR on
        Assert.True(endpoint.TryEnqueueInput(0x41));

        Run(chip, 2_000);

        Assert.Equal([0x41], output);
    }

    [Fact]
    public void Queue_HoldsOneServeOfTheFastestRate()
    {
        // 230400 baud with 8N1 carries about 460 characters in a 20 ms frame; one serve must be able to queue that many.
        var chip = new Mos6551(new SerialHostEndpoint(), 3_686_400, crystalMultiplier: 2) { EnhancedBaud = 230_400 };
        var accepted = 0;
        while (accepted < 10_000 && chip.TrySendToComputer(0)) accepted++;

        Assert.True(accepted >= 461, $"accepted {accepted}");
    }
}
