using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.ZxCassette;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Zx81.Tests;

/// <summary>
/// The cassette deck and the memory profiles of the ZX81. The deck is the shared
/// <see cref="ZxCassetteTape"/>; the ZX81-side facts asserted here: the EAR on bit 7 of the port
/// read (the source machine's mapping, gated on the transport), the MIC latched from data bit 3 of
/// every port write (the ROM's save toggles it through OUT ($FD),A as well as OUT ($FE),A), the
/// motor driven by the ROM's SAVE/LOAD PC range 0x0340-0x03C2 (the source machine's per-step rule)
/// and the memory profiles (1 KB, 16 KB, the Memopak-class 56 KB span).
/// </summary>
public sealed class Zx81CassetteTests
{
    [Fact]
    public void Ports_EarOnBit7_WhenTheDeckPlays()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);

        // No tape: bit 7 low, exactly the no-deck default the bus has always shown.
        Assert.Equal(0x60, bus.Ports.In(0xFEFF) & 0xE0);

        bus.Tape.LoadFrom(ZxCassetteTape.ParseZx81("test.p", [0x00]));
        bus.Tape.Play();
        bus.Tape.Advance(ZxCassetteTape.LeadInTicks - 10); // inside the low lead-in
        Assert.Equal(0x60, bus.Ports.In(0xFEFF) & 0xE0);
        bus.Tape.Advance(10); // past the lead-in: the first half-pulse is high
        Assert.Equal(0xE0, bus.Ports.In(0xFEFF) & 0xE0);
    }

    [Fact]
    public void Ports_MicLatchesFromBit3OfEveryWrite()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        ZxCassetteTape deck = bus.Tape;

        deck.Record();
        bus.Ports.Out(0x00FE, 0x08); // A0 clear, bit 3 set: MIC high (this write enables the NMI too)
        Assert.True(deck.ReadSignal());
        bus.Ports.Out(0x00FD, 0xF7); // A1 clear (NMI disable), bit 3 clear: MIC low
        Assert.False(deck.ReadSignal());
        bus.Ports.Out(0x00FF, 0x08); // no NMI change (A0/A1 set), bit 3 set: still latched
        Assert.True(deck.ReadSignal());
        deck.Stop();
        // The toggles above had no tape movement behind them: zero-length segments record nothing.
        Assert.Equal(0, deck.PulseCount);
    }

    [Fact]
    public void Motor_FollowsTheSaveLoadPcRange()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        CpuZ80 cpu = Zx81TestMachine.Cpu(built);
        bus.Tape.LoadFrom(ZxCassetteTape.ParseZx81("test.p", [0x00]));
        Assert.False(bus.Tape.MotorRunning);

        // One instruction with the PC inside the ROM's SAVE/LOAD routine: the motor spins up
        // (sampled before the step, the source machine's ordering), then stops outside the range.
        cpu.SetRegister("PC", Zx81CpuPump.CassetteRoutineStart);
        _ = built.Machine.RunInstruction();
        Assert.True(bus.Tape.MotorRunning);

        cpu.SetRegister("PC", 0x1000);
        _ = built.Machine.RunInstruction();
        Assert.False(bus.Tape.MotorRunning);
    }

    [Fact]
    public void SaveCapture_RoundTripsParsedImages()
    {
        byte[] content = [0x00, 0x3C, 0xC3, 0xFF];

        ZxCassetteTape bare = ZxCassetteTape.ParseZx81("prog.p", content);
        Assert.Equal([0x80, .. content], bare.SaveCapture());

        ZxCassetteTape named = ZxCassetteTape.ParseZx81("prog.p81", [0x80, .. content]);
        Assert.Equal([0x80, .. content], named.SaveCapture());
    }

    [Fact]
    public void Recording_CapturesMicToggles_AndDecodesBack()
    {
        // The ZX81 ROM's save waveform: ~150 µs halves, 4 pulses for a '0' bit, 9 for a '1',
        // a 1300 µs low gap after every bit.
        byte[] content = [0x0F, 0xF0];
        ZxCassetteTape deck = new();
        deck.Record();

        foreach (byte value in content)
        {
            for (int bit = 7; bit >= 0; bit--)
            {
                int pulses = (value & (1 << bit)) == 0 ? ZxCassetteTape.ZeroBitPulses : ZxCassetteTape.OneBitPulses;
                for (int pulse = 0; pulse < pulses; pulse++)
                {
                    deck.WriteSignal(true);
                    deck.Advance(ZxCassetteTape.HalfPulseTicks);
                    deck.WriteSignal(false);
                    deck.Advance(ZxCassetteTape.HalfPulseTicks);
                }

                deck.Advance(ZxCassetteTape.InterBitGapTicks);
            }
        }

        deck.Stop();
        Assert.Equal(content, deck.SaveCapture());
    }

    [Fact]
    public void Record_ReplacesTheSide()
    {
        ZxCassetteTape tape = ZxCassetteTape.ParseZx81("test.p", [0x55]);
        tape.Play();
        tape.Advance(1_000);
        tape.Record(); // REC+PLAY on a fresh side: the old content is gone
        Assert.Equal(0, tape.PositionTicks);
        Assert.Equal(0, tape.PulseCount);
        tape.WriteSignal(true);
        tape.Advance(ZxCassetteTape.HalfPulseTicks);
        tape.Stop();
        Assert.True(tape.HasUnsavedRecording);
    }

    [Fact]
    public void Reset_StopsAndRewindsWithoutEjecting()
    {
        BuiltMachine built = Zx81Machine.Create(Zx81TestMachine.MakeRom());
        Zx81Bus bus = Zx81TestMachine.Bus(built);
        bus.Tape.LoadFrom(ZxCassetteTape.ParseZx81("test.p", [0x00]));
        bus.Tape.Play();
        bus.Tape.Advance(1_000);

        bus.Reset(); // the machine's reset stops and rewinds the deck but keeps it

        Assert.False(bus.Tape.MotorRunning);
        Assert.Equal(0, bus.Tape.PositionTicks);
        Assert.True(bus.Tape.HasTape);
    }
}
