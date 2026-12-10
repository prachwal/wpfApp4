using WpfApp4.Emu.Chips.C64.Cia;

namespace WpfApp4.Emu.Tests.Devices;

/// <summary>
/// Timing of the 6526 timer pipeline. The model follows the published reverse-engineered pipeline (Nuotio/VICE, libsidplayfp):
/// a start takes two cycles to reach the counter, a force load two cycles, a cascade from timer A one cycle.
/// It was not measured on a chip, so these tests pin the model, not a hardware capture.
/// </summary>
public sealed class Cia6526PipelineTests
{
    private static Cia6526 Started(byte latch, byte control = 0x01, byte register = Cia6526.ControlAOffset)
    {
        var cia = new Cia6526(C64SystemClock.Pal);
        cia.Write(Cia6526.TimerALowOffset, latch);
        cia.Write(Cia6526.TimerAHighOffset, 0);
        cia.Write(register, control);
        return cia;
    }

    private static void Ticks(Cia6526 cia, int count)
    {
        for (int i = 0; i < count; i++)
            cia.Tick();
    }

    [Fact]
    public void StartTakesTwoCyclesBeforeTheFirstCount()
    {
        Cia6526 cia = Started(10);

        Ticks(cia, 2);
        Assert.Equal(10, cia.TimerACounter);

        Ticks(cia, 1);
        Assert.Equal(9, cia.TimerACounter);
    }

    [Fact]
    public void ContinuousTimerNeverShowsZeroAndReloadsEveryLatchPlusOneCycles()
    {
        Cia6526 cia = Started(2);
        var seen = new List<int>();
        for (int i = 0; i < 8; i++)
        {
            cia.Tick();
            seen.Add(cia.TimerACounter);
        }

        // two start cycles, then 2 1 and a hidden zero (reload) every third cycle; Lorenz cia1ta reads 1 and then 2
        Assert.Equal([2, 2, 1, 2, 2, 1, 2, 2], seen);
    }

    [Fact]
    public void StoppingTheTimerLetsTwoMoreCountsThroughThePipeline()
    {
        Cia6526 cia = Started(100);
        Ticks(cia, 6); // counting, 100 - 4
        Assert.Equal(96, cia.TimerACounter);

        cia.Write(Cia6526.ControlAOffset, 0x00);
        Ticks(cia, 5);

        Assert.Equal(94, cia.TimerACounter);
    }

    [Fact]
    public void ForceLoadReachesTheCounterAfterTwoCycles()
    {
        var cia = new Cia6526(C64SystemClock.Pal);
        cia.Write(Cia6526.TimerALowOffset, 10);
        cia.Write(Cia6526.TimerAHighOffset, 0); // stopped: counter loads
        cia.Write(Cia6526.TimerALowOffset, 3);  // only the latch changes now
        cia.Write(Cia6526.ControlAOffset, 0x10);

        Ticks(cia, 1);
        Assert.Equal(10, cia.TimerACounter);

        Ticks(cia, 1);
        Assert.Equal(3, cia.TimerACounter);
        Assert.Equal(0x00, cia.Read(Cia6526.ControlAOffset)); // the strobe bit is never stored
    }

    [Fact]
    public void OneShotStopsAtUnderflowAndClearsTheStartBit()
    {
        Cia6526 cia = Started(2, 0x09);

        Ticks(cia, 5);

        Assert.Equal(0x01, cia.InterruptLatch & 0x01);
        Assert.Equal(0x08, cia.Read(Cia6526.ControlAOffset));
        cia.Read(Cia6526.InterruptControlOffset);
        Ticks(cia, 20);
        Assert.Equal(0, cia.InterruptLatch);
        Assert.Equal(2, cia.TimerACounter);
    }

    [Fact]
    public void TimerBCountsUnderflowsOfTimerAOneCycleLater()
    {
        var cia = new Cia6526(C64SystemClock.Pal);
        cia.Write(Cia6526.TimerALowOffset, 0);
        cia.Write(Cia6526.TimerAHighOffset, 0);
        cia.Write(Cia6526.TimerBLowOffset, 5);
        cia.Write(Cia6526.TimerBHighOffset, 0);
        cia.Write(Cia6526.ControlBOffset, 0x41); // count underflows of A
        cia.Write(Cia6526.ControlAOffset, 0x01);

        Ticks(cia, 3); // A underflows on the third cycle
        Assert.Equal(5, cia.TimerBCounter);

        Ticks(cia, 1);
        Assert.Equal(4, cia.TimerBCounter);
    }

    [Fact]
    public void InterruptControlBit7FollowsTheMask()
    {
        Cia6526 cia = Started(2);
        Ticks(cia, 4); // the flag is set now
        Assert.Equal(0x01, cia.InterruptLatch & 0x01);
        Assert.Equal(0x01, cia.Read(Cia6526.InterruptControlOffset)); // nothing is enabled: no bit 7

        cia = Started(2);
        cia.Write(Cia6526.InterruptControlOffset, 0x81);
        Ticks(cia, 4);
        Assert.False(cia.IrqAsserted); // old 6526: the line follows the flag one cycle later
        Ticks(cia, 1);
        Assert.True(cia.IrqAsserted);
        Assert.Equal(0x81, cia.Read(Cia6526.InterruptControlOffset));

        var newer = new Cia6526(C64SystemClock.Pal) { Revision = Cia6526Revision.Mos6526A };
        newer.Write(Cia6526.TimerALowOffset, 2);
        newer.Write(Cia6526.TimerAHighOffset, 0);
        newer.Write(Cia6526.InterruptControlOffset, 0x81);
        newer.Write(Cia6526.ControlAOffset, 0x01);
        Ticks(newer, 4);
        Assert.True(newer.IrqAsserted); // 6526A: same cycle
    }

    [Fact]
    public void InterruptStaysUpAfterTheMaskIsClearedUntilTheRegisterIsRead()
    {
        // Lorenz imr: a flag that fired while enabled keeps /IRQ and ICR bit 7 up when the mask is cleared afterwards.
        Cia6526 cia = Started(2);
        cia.Write(Cia6526.InterruptControlOffset, 0x81);
        Ticks(cia, 6);
        Assert.True(cia.IrqAsserted);

        cia.Write(Cia6526.InterruptControlOffset, 0x7F);
        Assert.True(cia.IrqAsserted);
        Assert.Equal(0x81, cia.Read(Cia6526.InterruptControlOffset));
        Assert.False(cia.IrqAsserted);
        Assert.Equal(0x00, cia.Read(Cia6526.InterruptControlOffset));
    }

    [Fact]
    public void FlagThatFiredWhileDisabledDoesNotRaiseTheInterruptWhenTheMaskStaysClear()
    {
        Cia6526 cia = Started(2);
        Ticks(cia, 6);
        cia.Write(Cia6526.InterruptControlOffset, 0x7F);
        Assert.False(cia.IrqAsserted);
        Assert.Equal(0x01, cia.Read(Cia6526.InterruptControlOffset));
    }

    [Fact]
    public void StateRoundTripKeepsTheHeldInterrupt()
    {
        Cia6526 cia = Started(2);
        cia.Write(Cia6526.InterruptControlOffset, 0x81);
        Ticks(cia, 6);
        cia.Write(Cia6526.InterruptControlOffset, 0x7F);

        var copy = new Cia6526(C64SystemClock.Pal);
        copy.RestoreState(cia.CaptureState());

        Assert.True(copy.IrqAsserted);
        Assert.Equal(0x81, copy.Read(Cia6526.InterruptControlOffset));
    }

    [Fact]
    public void TimerOutputOnPortBOverridesTheDirectionRegisterAndRaisesThePinEvent()
    {
        Cia6526 cia = Started(1, 0x03); // PBON, pulse, start
        var seen = new List<byte>();
        cia.PortBPinsChanged += seen.Add;

        Ticks(cia, 3); // underflow on the third cycle (latch 1)

        Assert.Equal(0x40, cia.PortBPins & 0x40);
        Ticks(cia, 1);
        Assert.Equal(0, cia.PortBPins & 0x40);
        Assert.Equal(2, seen.Count);
        Assert.Equal(0x40, seen[0] & 0x40);
        Assert.Equal(0, seen[1] & 0x40);
    }

    [Fact]
    public void WritingHour12InTheClockFlipsAmPmButNotTheAlarm()
    {
        var cia = new Cia6526(C64SystemClock.Pal);
        cia.Write(Cia6526.TimeOfDayHoursOffset, 0x12);
        cia.Write(Cia6526.TimeOfDayTenthsOffset, 0x00);
        Assert.Equal(0x92, cia.Read(Cia6526.TimeOfDayHoursOffset));
        cia.Read(Cia6526.TimeOfDayTenthsOffset);

        cia.Write(Cia6526.ControlBOffset, 0x80);
        cia.Write(Cia6526.TimeOfDayHoursOffset, 0x12);
        cia.Write(Cia6526.ControlBOffset, 0x00);
        Assert.Equal(0x92, cia.Read(Cia6526.TimeOfDayHoursOffset)); // the clock still reads back the flipped value
        Assert.Equal(0x12, cia.CaptureState().TimeOfDayAlarmHours);
    }

    [Fact]
    public void StateRoundTripKeepsThePipelineMidCount()
    {
        Cia6526 original = Started(50);
        Ticks(original, 10);
        var restored = new Cia6526(C64SystemClock.Pal);
        restored.RestoreState(original.CaptureState());

        Ticks(original, 7);
        Ticks(restored, 7);

        Assert.Equal(original.TimerACounter, restored.TimerACounter);
    }

    [Fact]
    public void OldStateWithoutPipelineFieldsRestoresARunningTimerAsCounting()
    {
        Cia6526 original = Started(50);
        Ticks(original, 10);
        Cia6526State old = original.CaptureState() with { TimerAPipeline = -1, TimerBPipeline = -1 };
        var restored = new Cia6526(C64SystemClock.Pal);
        restored.RestoreState(old);

        Ticks(restored, 5);

        Assert.Equal(original.TimerACounter - 5, restored.TimerACounter);
    }
}
