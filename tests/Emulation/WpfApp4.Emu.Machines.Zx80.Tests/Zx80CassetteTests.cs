using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.ZxCassette;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Zx80.Tests;

/// <summary>
/// The cassette deck and the memory profiles of the ZX80. The deck is the shared
/// <see cref="ZxCassetteTape"/> (the ZX81 runs the same class); the ZX80-side facts asserted here:
/// the ROM save waveform (4/9 pulses of ~150 µs halves + the 1300 µs gap — the ZX80 ROM's own save
/// loop at 0x01CE-0x01E6 computes the pulse count as SBC A,A / AND 05 / ADD A,04), the motor that
/// turns on with <see cref="Zx80Bus.LoadTape"/> (the source machine's ZX80 rule) and the port wiring
/// (EAR on bit 7 of the read — the ROM's LOAD edge routines land bit 7 in carry; MIC on data bit 3
/// of every write, ungated, because the ROM toggles it through OUT ($FF),A).
/// </summary>
public sealed class Zx80CassetteTests
{
    [Fact]
    public void Parse_EncodesRomWaveform_WithLeadIn()
    {
        // Five seconds of low lead-in, then 8 bits × (pulses × 2 halves + the 1300 µs gap).
        int zeroBitTicks = ZxCassetteTape.ZeroBitPulses * 2 * ZxCassetteTape.HalfPulseTicks + ZxCassetteTape.InterBitGapTicks;
        int oneBitTicks = ZxCassetteTape.OneBitPulses * 2 * ZxCassetteTape.HalfPulseTicks + ZxCassetteTape.InterBitGapTicks;

        ZxCassetteTape zeros = ZxCassetteTape.ParseZx80("zero.o", [0x00]);
        Assert.Equal(ZxCassetteTape.LeadInTicks + 8L * zeroBitTicks, zeros.LengthTicks);
        Assert.Equal(1 + 8 * (ZxCassetteTape.ZeroBitPulses * 2 + 1), zeros.PulseCount);

        ZxCassetteTape ones = ZxCassetteTape.ParseZx80("one.o", [0xFF]);
        Assert.Equal(ZxCassetteTape.LeadInTicks + 8L * oneBitTicks, ones.LengthTicks);
        Assert.Equal(1 + 8 * (ZxCassetteTape.OneBitPulses * 2 + 1), ones.PulseCount);
    }

    [Fact]
    public void Transport_AdvancesOnlyWithMotorRunning()
    {
        ZxCassetteTape tape = ZxCassetteTape.ParseZx80("test.o", [0x00]);
        tape.Advance(1_000_000); // motor off: nothing moves
        Assert.Equal(0, tape.PositionTicks);

        tape.Play();
        tape.Advance(5_000_000); // the lead-in
        Assert.True(tape.ReadSignal()); // the first pulse half is high after the lead-in
        Assert.False(tape.AtEnd);
    }

    [Fact]
    public void SaveCapture_RoundTripsParsedImages()
    {
        byte[] content = [0x00, 0x55, 0xAA, 0xFF, 0x76];

        ZxCassetteTape zx80 = ZxCassetteTape.ParseZx80("prog.o", content);
        Assert.Equal(content, zx80.SaveCapture());

        // A bare .p gets the synthetic name terminator in front (the source machine's parse rule);
        // a .p81 dump carries its own and stays verbatim.
        ZxCassetteTape zx81 = ZxCassetteTape.ParseZx81("prog.p", content);
        Assert.Equal([0x80, .. content], zx81.SaveCapture());
        ZxCassetteTape named = ZxCassetteTape.ParseZx81("prog.p81", [0x80, .. content]);
        Assert.Equal([0x80, .. content], named.SaveCapture());
    }

    [Fact]
    public void Recording_CapturesMicToggles_AndDecodesBack()
    {
        byte[] content = [0x0F, 0xF0];

        // Drive the MIC the way the ZX80 ROM's save loop does: ~150 µs halves, 4 pulses for a '0'
        // bit, 9 for a '1', a 1300 µs low gap after every bit.
        ZxCassetteTape deck = new();
        deck.Record();
        Assert.True(deck.MotorRunning);
        Assert.True(deck.IsRecording);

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

                deck.Advance(ZxCassetteTape.InterBitGapTicks); // the gap merges into the open low segment
            }
        }

        deck.Stop();
        Assert.False(deck.MotorRunning);
        Assert.True(deck.HasUnsavedRecording);
        Assert.Equal(content, deck.SaveCapture());
    }

    [Fact]
    public void Recording_WithoutArmedRecord_WritesNothing()
    {
        ZxCassetteTape tape = ZxCassetteTape.ParseZx80("test.o", [0x55]);
        tape.Play();
        tape.WriteSignal(true); // MIC toggles with the deck only playing: the tape is not erased
        tape.Advance(10_000);
        Assert.False(tape.HasUnsavedRecording);
        Assert.Equal([0x55], tape.SaveCapture());
    }

    [Fact]
    public void Eject_UnloadsTheTape()
    {
        ZxCassetteTape tape = ZxCassetteTape.ParseZx80("test.o", [0x55]);
        tape.Play();
        tape.Eject();
        Assert.False(tape.HasTape);
        Assert.Equal(0, tape.PulseCount);
        Assert.False(tape.MotorRunning);
        Assert.True(tape.ReadSignal()); // idle high without a tape
    }

    [Fact]
    public void Bus_LoadTape_StartsTheMotor_LikeTheSourceMachine()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.HaltLoopRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        Assert.False(bus.Tape.MotorRunning);
        bus.LoadTape(ZxCassetteTape.ParseZx80("test.o", [0x00]));
        Assert.True(bus.Tape.MotorRunning);
        Assert.Equal("test.o", bus.Tape.TapeName);

        // The deck rides the machine's device list and ticks at the 1 MHz tape clock.
        Assert.True(built.Devices.TryGetValue("tape", out IDevice? device));
        Assert.Same(bus.Tape, device);
        built.Machine.Run(Zx80Machine.FrameCycles, CancellationToken.None);
        Assert.True(bus.Tape.PositionTicks > 0);
    }

    [Fact]
    public void Ports_EarOnBit7_MicOnBit3OfEveryWrite()
    {
        BuiltMachine built = Zx80Machine.Create(Zx80TestMachine.HaltLoopRom());
        Zx80Bus bus = Zx80TestMachine.Bus(built);

        // Idle (no tape): the EAR reads high — bit 7 of the value the ROM's edge loop samples;
        // bits 0-4 are the keyboard columns (all released), bit 5 sits high.
        Assert.Equal(0xBF, bus.Ports.In(0x7FFE));

        // A deck playing through the low lead-in pulls bit 7 down; the keyboard bits are untouched.
        bus.LoadTape(ZxCassetteTape.ParseZx80("test.o", [0x00]));
        ZxCassetteTape deck = bus.Tape;
        deck.Advance(ZxCassetteTape.LeadInTicks - 10); // still inside the low lead-in
        Assert.Equal(0x3F, bus.Ports.In(0x7FFE));

        // MIC: data bit 3 of the write latches the level, with or without A0 — the ROM's save
        // toggles through OUT ($FF),A (A0 set).
        deck.Record();
        bus.Ports.Out(0x00FF, 0x08);
        Assert.True(deck.ReadSignal());
        bus.Ports.Out(0x00FF, 0xF7);
        Assert.False(deck.ReadSignal());
        bus.Ports.Out(0x00FE, 0x08); // A0 clear: the same latch
        Assert.True(deck.ReadSignal());
        deck.Stop();
    }

    [Fact]
    public void Recording_FollowsTransportTiming()
    {
        // A MIC toggle without tape movement records nothing (a zero-length segment); the segments
        // stretch with the transport — the recorded waveform's timing is the deck's, not the writes'.
        ZxCassetteTape deck = new();
        deck.Record();
        deck.WriteSignal(true);
        deck.WriteSignal(false);
        Assert.False(deck.HasUnsavedRecording);
        Assert.Empty(deck.SaveCapture());

        deck.WriteSignal(true);
        deck.Advance(ZxCassetteTape.HalfPulseTicks);
        deck.WriteSignal(false);
        deck.Advance(ZxCassetteTape.HalfPulseTicks + ZxCassetteTape.InterBitGapTicks);
        deck.Stop();
        // One '0' bit: 8 half-pulses → 0x00... a single bit makes one byte padded with '0's? No:
        // the run is one bit short of a byte, so the partial byte is dropped — an incomplete
        // recording decodes to the whole bytes it holds.
        Assert.Empty(deck.SaveCapture());
    }
}
