using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// T15 stage 2 core: the AT takes its CPU clock from the profile (PS/2 286: 10 MHz) with COM1 and the mouse on the 4.77 MHz base clock, the
/// optional LPT1, and System Control Port A (92h: bit 1 = A20, bit 0 = hot reset latch; IBM PS/2 Model 50 Technical Reference, System Control Port A, rys. 3-25), which only PS/2 boards have.
/// </summary>
public sealed class PcAtClockAndSystemPortTests
{
    private const long Ps2Clock = 10_000_000;

    private static BuiltMachine Build(long clockHz, PcAtHardware hardware, byte[]? bios = null) =>
        PcAtMachine.Create(new MachineProfile("ps2-286", "80286", clockHz, [], [], []), bios is null ? null : (ReadOnlyMemory<byte>?)bios, hardware with { CmosDirectory = AtTestSupport.TempCmosDirectory() });

    private static void StartMouse(AtBus bus)
    {
        bus.Out(0x3FB, 0x80); // 1200 baud 7N1, DTR+RTS powers the mouse, which identifies itself with 'M'
        bus.Out(0x3F8, 96);
        bus.Out(0x3F9, 0);
        bus.Out(0x3FB, 0x02);
        bus.Out(0x3FC, 0x03);
    }

    private static long CyclesToFirstMouseByte(long clockHz)
    {
        var bus = (AtBus)Build(clockHz, new PcAtHardware(Com1: true, SerialMouse: true)).Machine.Bus;
        StartMouse(bus);
        for (long done = 0; done < 4_000_000; done += 50)
        {
            bus.Advance(50);
            if ((bus.In(0x3FD) & 0x01) != 0) return done;
        }

        return -1;
    }

    [Fact]
    public void Uart_BaudTimingFollowsTheBaseClock_SoItTakesMoreCpuCyclesAtTenMegahertz()
    {
        var slow = CyclesToFirstMouseByte(PcAtMachine.ClockHz);
        var fast = CyclesToFirstMouseByte(Ps2Clock);

        Assert.True(slow > 0);
        Assert.InRange((double)fast / slow, (double)Ps2Clock / PcAtMachine.ClockHz - 0.02, (double)Ps2Clock / PcAtMachine.ClockHz + 0.02);
    }

    [Fact]
    public void TheMouse_IsAdvancedByTheBusOnly_NotASecondTimeByTheMachine()
    {
        // A busy-loop BIOS (JMP $) so that Machine.Run really advances the devices.
        var bios = PcAtMachine.CreateTestBios();
        bios[0] = 0xEB;
        bios[1] = 0xFE;
        var built = Build(Ps2Clock, new PcAtHardware(Com1: true, SerialMouse: true), bios);
        var bus = (AtBus)built.Machine.Bus;
        StartMouse(bus);
        var expected = CyclesToFirstMouseByte(Ps2Clock);

        long ran = 0;
        while (ran < 4_000_000 && (bus.In(0x3FD) & 0x01) == 0)
        {
            built.Machine.Run(64, CancellationToken.None);
            ran = built.Machine.TotalCpuCycles;
        }

        Assert.InRange(ran, expected * 0.97, expected * 1.03 + 200);
    }

    [Fact]
    public void MachineTiming_UsesTheProfileClock()
    {
        Assert.Equal(Ps2Clock, Build(Ps2Clock, new PcAtHardware()).Machine.Timing.CpuClockHz);
    }

    [Fact]
    public void Lpt1_IsOnlyThereWhenFitted_AtTheStandardPorts()
    {
        var without = (AtBus)Build(Ps2Clock, new PcAtHardware()).Machine.Bus;
        var with = (AtBus)Build(Ps2Clock, new PcAtHardware(Lpt1: true)).Machine.Bus;

        Assert.Null(without.Lpt1);
        Assert.Equal(0xFF, without.In(0x379));
        with.Out(0x378, 0xA5);
        Assert.Equal(0xA5, with.In(0x378));
        Assert.Equal(0xD8, with.In(0x379) & 0xF8); // ready, not busy, no paper
    }

    private static bool A20Open(AtBus bus)
    {
        bus.Write(0x000000, 0x11);
        bus.Write(0x100000, 0x22); // wraps onto 0 with A20 closed
        var open = bus.Read(0x000000) == 0x11;
        bus.Write(0x100000, 0);
        bus.Write(0x000000, 0);
        return open;
    }

    [Fact]
    public void Port92_BitOne_OpensTheA20Gate_AndIsOredWithThe8042()
    {
        var bus = (AtBus)Build(Ps2Clock, new PcAtHardware(SystemControlPortA: true)).Machine.Bus;
        Assert.False(A20Open(bus));

        bus.Out(0x92, 0x02);
        Assert.True(A20Open(bus));
        Assert.Equal(0x02, bus.In(0x92));

        bus.Out(0x92, 0x00);
        Assert.False(A20Open(bus));

        bus.Out(0x64, 0xD1); // 8042: write output port, bit 1 = A20
        bus.Out(0x60, 0x02);
        bus.Out(0x92, 0x00);
        Assert.True(A20Open(bus)); // either source keeps the gate open
        bus.Out(0x92, 0x02);
        bus.Out(0x64, 0xD1);
        bus.Out(0x60, 0x00);
        Assert.True(A20Open(bus)); // 92h alone still holds it
    }

    // Source for the Port92 tests: IBM PS/2 Model 50 Technical Reference, System Control Port A, rys. 3-25 (fig. 3-25).
    [Fact]
    public void Port92_BitZero_PulsesOnA0To1Write_AndTheLatchStaysOneUntilWrittenZeroOrSystemReset()
    {
        var bus = (AtBus)Build(Ps2Clock, new PcAtHardware(SystemControlPortA: true)).Machine.Bus;
        var resets = 0;
        bus.ResetRequested += () => resets++;

        bus.Out(0x92, 0x02);
        Assert.Equal(0, resets);
        bus.Out(0x92, 0x03);
        Assert.Equal(1, resets);
        Assert.Equal(0x03, bus.In(0x92)); // the latch stays 1 and A20 is kept (the hot reset resets only the CPU)

        bus.Out(0x92, 0x03); // 1->1 is no new edge
        Assert.Equal(1, resets);

        bus.Out(0x92, 0x02); // a write of 0 clears the latch
        Assert.Equal(0x02, bus.In(0x92));
        bus.Out(0x92, 0x03);
        Assert.Equal(2, resets);

        bus.Reset(); // a system reset clears the latch
        Assert.Equal(0x00, bus.In(0x92));
    }

    [Fact]
    public void Port92_LightsLatch_WatchdogAndReservedBitsReadZero_LockLatchIsNotClearedByWrites()
    {
        var bus = (AtBus)Build(Ps2Clock, new PcAtHardware(SystemControlPortA: true)).Machine.Bus;
        Assert.Equal(0x00, bus.In(0x92));

        bus.Out(0x92, 0xFC); // bits 7,6,5,4,3,2 and nothing else
        Assert.Equal(0xC8, bus.In(0x92)); // 7,6 lights and 3 lock latch only; 5,4 (watchdog read only) and 2 read 0

        bus.Out(0x92, 0x00);
        Assert.Equal(0x08, bus.In(0x92)); // lights cleared, the lock latch stays (power-on reset only)
    }

    [Fact]
    public void Port92_IsAbsentOnABoardWithoutIt_LikeThe5170()
    {
        var bus = (AtBus)Build(PcAtMachine.ClockHz, new PcAtHardware()).Machine.Bus;
        var resets = 0;
        bus.ResetRequested += () => resets++;

        bus.Out(0x92, 0x03);

        Assert.Equal(0xFF, bus.In(0x92));
        Assert.Equal(0, resets);
        Assert.False(A20Open(bus));
    }
}
