using FluentAssertions;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Runtime.Profiles;
using Xunit;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// The CPU clock comes from the profile (PS/2 25/30: 8 MHz), not from <see cref="PcMachine.ClockHz"/>; the chips keep counting
/// on the 4.77 MHz base, the floppy controller on the CPU clock. Also the AT-compatible FDC (3F7h), the 3.5" 720 KB drive and the 8087.
/// </summary>
public sealed class PcClockTests
{
    private const long Ps2Clock = 8_000_000;

    private static BuiltMachine Build(long clockHz, PcHardware? hardware = null)
    {
        var bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4); // HLT
        return PcMachine.Create(new MachineProfile(PcMachine.ProfileName, "8086", clockHz, [], [], []), bios, hardware);
    }

    private static int PitCountAfter(long clockHz, long cycles)
    {
        var bus = (PcBus)Build(clockHz).Machine.Bus;
        bus.Out(0x43, 0x30); // channel 0, LSB/MSB, mode 0
        bus.Out(0x40, 0x60);
        bus.Out(0x40, 0xEA); // 60000
        bus.Advance(cycles);
        bus.Out(0x43, 0x00); // latch
        var low = bus.In(0x40);
        return low | bus.In(0x40) << 8;
    }

    [Fact]
    public void Pit_CountsAtTheBaseClockWhateverTheCpuClock()
    {
        // 100 000 cycles: at 4.77 MHz = 25 000 PIT ticks (CPU clock / 4); at 8 MHz = 59 659 base cycles = 14 914 ticks.
        PitCountAfter(PcMachine.ClockHz, 100_000).Should().Be(60_000 - 25_000);
        PitCountAfter(Ps2Clock, 100_000).Should().BeInRange(60_000 - 14_915, 60_000 - 14_913);
    }

    [Fact]
    public void Pit_TimeIsTheSameForTheSameWallTime()
    {
        // One tenth of a second of each machine gives the same PIT count (within a tick), the 8 MHz one with more CPU cycles.
        var slow = PitCountAfter(PcMachine.ClockHz, PcMachine.ClockHz / 40);
        var fast = PitCountAfter(Ps2Clock, Ps2Clock / 40);

        Math.Abs(slow - fast).Should().BeLessThanOrEqualTo(1);
    }

    private static long CyclesToFirstMouseByte(long clockHz)
    {
        var built = Build(clockHz, new PcHardware(Com1: true, SerialMouse: true));
        var bus = (PcBus)built.Machine.Bus;
        bus.Out(0x3FB, 0x80); // 1200 baud 7N1, DTR+RTS powers the mouse, which identifies itself with 'M'
        bus.Out(0x3F8, 96);
        bus.Out(0x3F9, 0);
        bus.Out(0x3FB, 0x02);
        bus.Out(0x3FC, 0x03);
        for (long done = 0; done < 2_000_000; done += 50)
        {
            bus.Advance(50);
            if ((bus.In(0x3FD) & 0x01) != 0) return done;
        }

        return -1;
    }

    [Fact]
    public void Uart_BaudTimingFollowsTheBaseClock_SoItTakesMoreCpuCyclesAtEightMegahertz()
    {
        var slow = CyclesToFirstMouseByte(PcMachine.ClockHz);
        var fast = CyclesToFirstMouseByte(Ps2Clock);

        slow.Should().BeGreaterThan(0);
        ((double)fast / slow).Should().BeApproximately((double)Ps2Clock / PcMachine.ClockHz, 0.02);
    }

    [Fact]
    public void Create_RefusesANonPositiveClock()
    {
        var act = () => Build(0);

        act.Should().Throw<ProfileException>();
    }

    [Fact]
    public void MachineTiming_UsesTheProfileClock()
    {
        Build(Ps2Clock).Machine.Timing.CpuClockHz.Should().Be(Ps2Clock);
    }

    [Fact]
    public void SaveState_RestoresScaledClockRemainder()
    {
        ((PcBus)Build(PcMachine.ClockHz).Machine.Bus).SaveStateSupported.Should().BeTrue();

        var eight = Build(Ps2Clock);
        var bus = (PcBus)eight.Machine.Bus;
        bus.Advance(3);
        var state = PcSaveState.Capture(PcMachine.ProfileName, 3, eight);
        var copy = Build(Ps2Clock);
        state.RestoreTo(copy);
        ((PcBus)copy.Machine.Bus).Advance(7);
        bus.Advance(7);
        PcSaveState.Capture(PcMachine.ProfileName, 10, copy).Serialize()
            .Should().Equal(PcSaveState.Capture(PcMachine.ProfileName, 10, eight).Serialize());
        var wrongClock = () => state.RestoreTo(Build(PcMachine.ClockHz));
        wrongClock.Should().Throw<InvalidDataException>();
    }

    [Fact]
    public void SaveState_IsSupportedWithAn8087AtTheBaseClock()
    {
        var withFpu = Build(PcMachine.ClockHz, new PcHardware(Coprocessor: true));

        ((PcBus)withFpu.Machine.Bus).SaveStateSupported.Should().BeTrue();
    }

    [Fact]
    public void FloppyController_HasNoSpeedRegisterOnAnXt_AndHasOneWhenAtCompatible()
    {
        var xt = (PcBus)Build(PcMachine.ClockHz).Machine.Bus;
        xt.In(0x3F7).Should().Be(0xFF);
        xt.Fdc.DataRateKbps.Should().Be(250);

        var ps2 = (PcBus)Build(Ps2Clock, new PcHardware(AtCompatibleFdc: true)).Machine.Bus;
        ps2.In(0x3F7).Should().Be(0, "no disk change flagged on a controller with the speed register");
        ps2.Out(0x3F7, 2);
        ps2.Fdc.DataRateKbps.Should().Be(250);
        ps2.Out(0x3F7, 0);
        ps2.Fdc.DataRateKbps.Should().Be(500);
    }

    [Fact]
    public void Floppy35720_BuildsOneDriveOf720KbWithoutDriveB()
    {
        var built = Build(Ps2Clock, new PcHardware(DriveB: false, Floppy35720: true, AtCompatibleFdc: true));
        var drives = ((FloppyDriveSet)built.Devices["floppy"]).Drives;
        var path = Path.Combine(Path.GetTempPath(), "wpfapp4-720-" + Guid.NewGuid().ToString("N") + ".img");
        File.WriteAllBytes(path, new byte[737_280]);
        try
        {
            drives.Should().HaveCount(1);
            drives[0].DriveStandard.Should().Contain("720");
            drives[0].Insert(path, writable: false);
            drives[0].Format!.Id.Should().Be("ibm-720");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Coprocessor_IsAttachedAndShowsInSw1()
    {
        PcSwitches.Sw1(new PcHardware(Coprocessor: true)).Should().Be((byte)(PcSwitches.Sw1(new PcHardware()) | 0x02));
        var built = Build(PcMachine.ClockHz, new PcHardware(Coprocessor: true));

        built.Machine.Cpu.Should().BeOfType<WpfApp4.Emu.Cpu.I8086.Cpu8086>();
    }
}
