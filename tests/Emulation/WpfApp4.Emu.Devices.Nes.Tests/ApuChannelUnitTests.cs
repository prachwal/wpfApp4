using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Devices.Nes.Tests;

/// <summary>
/// Envelope and sweep units of the pulse channels, tested directly (no ROM covers them). Reference: nesdev wiki "APU Envelope",
/// "APU Sweep". The channel is clocked by hand: <see cref="ApuChannel.ClockEnvelope"/> is a quarter frame,
/// <see cref="PulseChannel.ClockSweep"/> a half frame; <see cref="ApuChannel.EndCycle"/> applies the register write.
/// </summary>
public sealed class ApuChannelUnitTests
{
    private static PulseChannel Pulse(bool first, byte control, byte sweep = 0x00, int period = 0x100)
    {
        var pulse = new PulseChannel(first);
        pulse.SetEnabled(true);
        pulse.WriteRegister(0, control);
        pulse.WriteRegister(1, sweep);
        pulse.WriteRegister(2, (byte)period);
        pulse.WriteRegister(3, (byte)((period >> 8) | 0x08)); // length index 1: 254
        pulse.EndCycle();
        return pulse;
    }

    [Fact]
    public void Envelope_Decays_One_Step_Every_Volume_Plus_One_Clocks_From_15()
    {
        var pulse = Pulse(true, 0x02); // no loop, decay mode, divider period 2 (3 clocks per step)

        pulse.ClockEnvelope(); // start: decay 15, divider 2
        Assert.Equal(15, pulse.EnvelopeVolume);
        pulse.ClockEnvelope(); // divider 1
        pulse.ClockEnvelope(); // divider 0
        Assert.Equal(15, pulse.EnvelopeVolume);
        pulse.ClockEnvelope(); // divider was 0: reload and step
        Assert.Equal(14, pulse.EnvelopeVolume);
        for (int i = 0; i < 3; i++)
        {
            pulse.ClockEnvelope();
        }

        Assert.Equal(13, pulse.EnvelopeVolume);
    }

    [Fact]
    public void Envelope_Without_Loop_Stops_At_0()
    {
        var pulse = Pulse(true, 0x00); // divider period 0: a step on every clock

        for (int i = 0; i < 40; i++)
        {
            pulse.ClockEnvelope();
        }

        Assert.Equal(0, pulse.EnvelopeVolume);
    }

    [Fact]
    public void Envelope_Loop_Reloads_To_15_After_0()
    {
        var pulse = Pulse(true, 0x20); // loop (the length halt bit), decay mode, divider period 0

        pulse.ClockEnvelope(); // start: 15
        for (int i = 0; i < 15; i++)
        {
            pulse.ClockEnvelope(); // 14 ... 0
        }

        Assert.Equal(0, pulse.EnvelopeVolume);
        pulse.ClockEnvelope();
        Assert.Equal(15, pulse.EnvelopeVolume);
    }

    [Fact]
    public void Envelope_Constant_Volume_Ignores_The_Decay()
    {
        var pulse = Pulse(true, 0x1A); // constant volume 10

        for (int i = 0; i < 30; i++)
        {
            pulse.ClockEnvelope();
        }

        Assert.Equal(10, pulse.EnvelopeVolume);
    }

    [Fact]
    public void Envelope_Restarts_After_A_Write_To_The_Fourth_Register()
    {
        var pulse = Pulse(true, 0x00);
        for (int i = 0; i < 6; i++)
        {
            pulse.ClockEnvelope();
        }

        Assert.Equal(10, pulse.EnvelopeVolume);

        pulse.WriteRegister(3, 0x08);
        pulse.EndCycle();
        Assert.Equal(10, pulse.EnvelopeVolume); // the restart waits for the next quarter frame clock
        pulse.ClockEnvelope();

        Assert.Equal(15, pulse.EnvelopeVolume);
    }

    [Fact]
    public void Sweep_Updates_Only_When_Its_Divider_Reaches_Zero_And_Reloads_It()
    {
        var pulse = Pulse(true, 0x1F, sweep: 0x91, period: 0x100); // enabled, divider period 1, no negate, shift 1

        pulse.ClockSweep(); // divider is 0: update (0x100 + 0x80), then the divider loads 1
        Assert.Equal(0x180, pulse.Period);
        pulse.ClockSweep(); // divider 1 -> 0
        Assert.Equal(0x180, pulse.Period);
        pulse.ClockSweep(); // divider 0: update again (0x180 + 0xC0)
        Assert.Equal(0x240, pulse.Period);
    }

    [Fact]
    public void Sweep_Reload_Flag_Reloads_The_Divider_Without_Waiting()
    {
        var pulse = Pulse(true, 0x1F, sweep: 0xA1, period: 0x100); // divider period 2
        pulse.ClockSweep(); // update, divider 2
        pulse.ClockSweep(); // 1
        Assert.Equal(0x180, pulse.Period);

        pulse.WriteRegister(1, 0xA1); // the reload flag is set again: the next clock reloads the divider (2) instead of counting down
        pulse.ClockSweep();
        pulse.ClockSweep(); // 1 again, still no update
        Assert.Equal(0x180, pulse.Period);
        pulse.ClockSweep(); // 0
        pulse.ClockSweep(); // divider 0: update
        Assert.True(pulse.Period > 0x180);
    }

    [Theory]
    [InlineData(0x90, 0x100)] // shift 0: no update (the target is still computed, but the unit does not apply it)
    [InlineData(0x91, 0x004)] // period below 8: muted
    [InlineData(0x91, 0x600)] // target 0x900 is above 0x7FF: muted
    [InlineData(0x11, 0x100)] // sweep disabled
    public void Sweep_Does_Not_Change_The_Period_When_Silenced_Or_Without_A_Shift(byte sweep, int period)
    {
        var pulse = Pulse(true, 0x1F, sweep: sweep, period: period);

        for (int i = 0; i < 6; i++)
        {
            pulse.ClockSweep();
        }

        Assert.Equal(period, pulse.Period);
    }

    [Fact]
    public void Sweep_Negate_Subtracts_One_Extra_On_Pulse_1_Only()
    {
        var pulse1 = Pulse(true, 0x1F, sweep: 0x99, period: 0x100); // enabled, divider 1, negate, shift 1
        var pulse2 = Pulse(false, 0x1F, sweep: 0x99, period: 0x100);

        pulse1.ClockSweep();
        pulse2.ClockSweep();

        Assert.Equal(0x100 - 0x80 - 1, pulse1.Period); // ones' complement
        Assert.Equal(0x100 - 0x80, pulse2.Period); // two's complement
    }

    [Fact]
    public void Target_Above_7FF_Mutes_The_Channel_Even_With_The_Sweep_Disabled()
    {
        var quiet = Pulse(true, 0x9F, sweep: 0x00, period: 0x400); // 50% duty, shift 0: target = 2 * period = 0x800
        var audible = Pulse(true, 0x9F, sweep: 0x00, period: 0x3FF); // 50% duty, target 0x7FE

        int quietMax = 0;
        int audibleMax = 0;
        for (int i = 0; i < 9000; i++)
        {
            quiet.ClockTimer();
            audible.ClockTimer();
            quietMax = Math.Max(quietMax, quiet.Output());
            audibleMax = Math.Max(audibleMax, audible.Output());
        }

        Assert.Equal(0, quietMax);
        Assert.Equal(15, audibleMax); // 0x3FF is the largest period that is not muted
    }
}
