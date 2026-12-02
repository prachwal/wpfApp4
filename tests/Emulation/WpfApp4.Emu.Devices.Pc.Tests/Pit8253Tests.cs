using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class Pit8253Tests
{
    [Fact]
    public void Mode1_ShouldPulseLowForCount_AfterGateRisingEdge()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0xB2);
        pit.Out(0x42, 3);
        pit.Out(0x42, 0);
        pit.SetGate(2, false);
        pit.SetGate(2, true);
        pit.GetOutput(2).Should().BeFalse();
        pit.Advance(11);
        pit.GetOutput(2).Should().BeFalse();
        pit.Advance(1);
        pit.GetOutput(2).Should().BeTrue();
        pit.GetMode(2).Should().Be(1);
    }

    [Fact]
    public void Mode4_ShouldStrobeLowForOneTick_AfterCount()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x38);
        pit.Out(0x40, 2);
        pit.Out(0x40, 0);
        pit.Advance(8);
        pit.GetOutput(0).Should().BeFalse();
        pit.Advance(4);
        pit.GetOutput(0).Should().BeTrue();
        pit.GetMode(0).Should().Be(4);
    }

    [Fact]
    public void Mode5_ShouldStartOnGateEdge()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0xBA);
        pit.Out(0x42, 2);
        pit.Out(0x42, 0);
        pit.Advance(12);
        pit.GetOutput(2).Should().BeTrue();
        pit.SetGate(2, false);
        pit.SetGate(2, true);
        pit.Advance(8);
        pit.GetOutput(2).Should().BeFalse();
        pit.Advance(4);
        pit.GetOutput(2).Should().BeTrue();
    }

    [Fact]
    public void Mode3_ShouldToggleOutputEveryHalfCount()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x36);
        pit.Out(0x40, 4);
        pit.Out(0x40, 0);
        var transitions = new List<bool>();
        pit.Channel0OutputChanged += transitions.Add;

        pit.Channel0Output.Should().BeTrue();
        pit.Advance(8);
        pit.Channel0Output.Should().BeFalse();
        pit.Advance(8);
        pit.Channel0Output.Should().BeTrue();
        transitions.Should().Equal(false, true);
    }

    [Fact]
    public void Mode0_ShouldRaiseOutputAtTerminalCount()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x30);
        pit.Out(0x40, 2);
        pit.Out(0x40, 0);
        pit.Advance(7);
        pit.Channel0Output.Should().BeFalse();
        pit.Advance(1);
        pit.Channel0Output.Should().BeTrue();
        ReadCounter0(pit).Should().Be(0);
        pit.Advance(4);
        ReadCounter0(pit).Should().Be(ushort.MaxValue);
    }

    [Fact]
    public void Mode0_TwoByteReload_ShouldPauseUntilSecondByte()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x30);
        pit.Out(0x40, 4);
        pit.Out(0x40, 0);
        pit.Advance(4);

        pit.Out(0x40, 2);
        pit.Advance(4);
        ReadCounter0(pit).Should().Be(3);

        pit.Out(0x40, 0);
        pit.Advance(8);
        pit.Channel0Output.Should().BeTrue();
    }

    [Fact]
    public void Mode0_ReloadAfterTerminalCount_ShouldSignalOutputLow()
    {
        var pit = new Pit8253();
        var transitions = new List<bool>();
        pit.Channel0OutputChanged += transitions.Add;
        pit.Out(0x43, 0x10);
        pit.Out(0x40, 1);
        pit.Advance(4);
        pit.Channel0Output.Should().BeTrue();

        pit.Out(0x40, 1);

        pit.Channel0Output.Should().BeFalse();
        transitions.Should().Equal(true, false);
    }

    [Fact]
    public void Mode0_GateLow_ShouldPauseAndResumeTheCounter()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x30);
        pit.Out(0x40, 4);
        pit.Out(0x40, 0);
        pit.Advance(4);
        pit.SetGate(0, false);
        pit.Advance(8);
        ReadCounter0(pit).Should().Be(3);

        pit.SetGate(0, true);
        pit.Advance(12);
        pit.Channel0Output.Should().BeTrue();
    }

    [Fact]
    public void Mode2_GateLow_ShouldStopCountingUntilRisingGateReloads()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0xB4); // channel 2, LSB/MSB, mode 2
        pit.Out(0x42, 4);
        pit.Out(0x42, 0);
        pit.SetGate(2, false);
        pit.Advance(40);
        ReadCounter2(pit).Should().Be(4);

        pit.SetGate(2, true);
        pit.Advance(4);
        ReadCounter2(pit).Should().Be(3);
    }

    [Fact]
    public void Mode2_NewCount_ShouldTakeEffectAfterCurrentPeriod()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x34);
        pit.Out(0x40, 4);
        pit.Out(0x40, 0);
        var transitions = new List<bool>();
        pit.Channel0OutputChanged += transitions.Add;
        pit.Advance(8);

        pit.Out(0x40, 6);
        pit.Out(0x40, 0);
        pit.Advance(8);

        pit.Channel0Output.Should().BeFalse();
        transitions.Should().Equal(false);

        pit.Advance(4);
        pit.Channel0Output.Should().BeTrue();
        pit.Advance(16);
        pit.Channel0Output.Should().BeTrue();
        pit.Advance(4);
        pit.Channel0Output.Should().BeFalse();
    }

    [Fact]
    public void Mode2_LowPulse_ShouldReadOneBeforeReload()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x34);
        pit.Out(0x40, 4);
        pit.Out(0x40, 0);

        pit.Advance(16);
        pit.Channel0Output.Should().BeFalse();
        ReadCounter0(pit).Should().Be(1);

        pit.Advance(4);
        pit.Channel0Output.Should().BeTrue();
        ReadCounter0(pit).Should().Be(3);
    }

    [Fact]
    public void Mode2_CountWrittenDuringLowPulse_ShouldApplyToNextPeriod()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x34);
        pit.Out(0x40, 4);
        pit.Out(0x40, 0);
        pit.Advance(16);
        pit.Channel0Output.Should().BeFalse();

        pit.Out(0x40, 8);
        pit.Out(0x40, 0);
        pit.Advance(4);
        pit.Channel0Output.Should().BeTrue();
        pit.Advance(24);
        pit.Channel0Output.Should().BeTrue();
        pit.Advance(4);
        pit.Channel0Output.Should().BeFalse();
    }

    [Fact]
    public void Mode3_CountOfOne_ShouldBehaveAsZeroMaximumCount()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x36);
        pit.Out(0x40, 1);
        pit.Out(0x40, 0);
        var transitions = new List<bool>();
        pit.Channel0OutputChanged += transitions.Add;

        pit.Advance(80);

        pit.Channel0Output.Should().BeTrue();
        transitions.Should().BeEmpty();
    }

    [Fact]
    public void Mode2_CountOfOne_ShouldNormalizeToTwo()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x34);
        pit.Out(0x40, 1);
        pit.Out(0x40, 0);
        var transitions = new List<bool>();
        pit.Channel0OutputChanged += transitions.Add;

        pit.Advance(8);
        pit.Channel0Output.Should().BeFalse();
        pit.Advance(4);
        pit.Channel0Output.Should().BeTrue();
        transitions.Should().Equal(false, true);
    }

    [Fact]
    public void LsbOnlyCount_ShouldClearPreviousHighByte()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x30);
        pit.Out(0x40, 0x34);
        pit.Out(0x40, 0x12);
        pit.Out(0x43, 0x10);
        pit.Out(0x40, 0x02);
        pit.Advance(4);

        pit.In(0x40).Should().Be(0x01);
    }

    [Fact]
    public void MsbOnlyCount_ShouldClearPreviousLowByte()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x30);
        pit.Out(0x40, 0x34);
        pit.Out(0x40, 0x12);
        pit.Out(0x43, 0x20);
        pit.Out(0x40, 0x01);
        pit.Advance(4);

        pit.In(0x40).Should().Be(0x00);
    }

    [Fact]
    public void CountLatch_ShouldPreserveMode3CountAcrossTimerAdvance()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x36);
        pit.Out(0x40, 4);
        pit.Out(0x40, 0);
        pit.Advance(8);

        pit.Out(0x43, 0x00);
        pit.Advance(8);

        pit.In(0x40).Should().Be(4);
        pit.In(0x40).Should().Be(0);
    }

    [Fact]
    public void Mode3OddCount_ShouldFollow8253CounterSequence()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x36);
        pit.Out(0x40, 5);
        pit.Out(0x40, 0);

        pit.Advance(4);
        ReadCounter0(pit).Should().Be(4);
        pit.Advance(4);
        ReadCounter0(pit).Should().Be(2);
        pit.Advance(4);
        pit.Channel0Output.Should().BeFalse();
        ReadCounter0(pit).Should().Be(5);
        pit.Advance(4);
        ReadCounter0(pit).Should().Be(2);
    }

    [Fact]
    public void Mode3_NewCount_ShouldTakeEffectAtNextOutputTransition()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x36);
        pit.Out(0x40, 4);
        pit.Out(0x40, 0);
        pit.Advance(4);

        pit.Out(0x40, 6);
        pit.Out(0x40, 0);
        pit.Advance(4);
        pit.Channel0Output.Should().BeFalse();
        pit.Advance(8);
        pit.Channel0Output.Should().BeFalse();
        pit.Advance(4);
        pit.Channel0Output.Should().BeTrue();
    }

    [Fact]
    public void Mode3_CountWrittenDuringLowPhase_ShouldApplyAtNextOutputTransition()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x36);
        pit.Out(0x40, 4);
        pit.Out(0x40, 0);
        pit.Advance(8);
        pit.Channel0Output.Should().BeFalse();

        pit.Out(0x40, 6);
        pit.Out(0x40, 0);
        pit.Advance(8);
        pit.Channel0Output.Should().BeTrue();
        pit.Advance(8);
        pit.Channel0Output.Should().BeTrue();
        pit.Advance(4);
        pit.Channel0Output.Should().BeFalse();
    }

    [Fact]
    public void Bcd_ShouldDecrementDecimallyAndReadBack()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x31); // channel 0, LSB/MSB, mode 0, BCD
        pit.Out(0x40, 0x10);
        pit.Out(0x40, 0x00);
        ReadCounter0(pit).Should().Be(0x0010);

        pit.Advance(4);
        ReadCounter0(pit).Should().Be(0x0009); // 10 -> 9, not 0x0F
    }

    [Fact]
    public void Bcd_TerminalCount_ShouldRaiseOutputAfterDecimalCount()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x31);
        pit.Out(0x40, 0x12);
        pit.Out(0x40, 0x00);

        pit.Advance(4 * 11);
        pit.Channel0Output.Should().BeFalse();
        pit.Advance(4);
        pit.Channel0Output.Should().BeTrue();
    }

    [Fact]
    public void Bcd_ZeroCount_ShouldWrapTo9999()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x31);
        pit.Out(0x40, 0x00);
        pit.Out(0x40, 0x00); // 0000 = 10000 counts

        pit.Advance(4 * 10000L);
        pit.Channel0Output.Should().BeTrue();
        pit.Advance(4);
        ReadCounter0(pit).Should().Be(0x9999);
    }

    [Fact]
    public void Bcd_Latch_ShouldReturnBcdSnapshot()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x31);
        pit.Out(0x40, 0x12);
        pit.Out(0x40, 0x00);
        pit.Advance(4 * 3);

        pit.Out(0x43, 0x00);
        pit.Advance(4 * 5);

        pit.In(0x40).Should().Be(0x09);
        pit.In(0x40).Should().Be(0x00);
    }

    [Fact]
    public void Bcd_Mode2_ShouldUseDecimalPeriod()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x35); // channel 0, LSB/MSB, mode 2, BCD
        pit.Out(0x40, 0x05);
        pit.Out(0x40, 0x00);

        pit.Advance(4 * 4);
        pit.Channel0Output.Should().BeTrue();
        pit.Advance(4);
        pit.Channel0Output.Should().BeFalse();
        pit.Advance(4);
        pit.Channel0Output.Should().BeTrue();
    }

    private static ushort ReadCounter0(Pit8253 pit) => (ushort)(pit.In(0x40) | (pit.In(0x40) << 8));
    private static ushort ReadCounter2(Pit8253 pit) => (ushort)(pit.In(0x42) | (pit.In(0x42) << 8));
}
