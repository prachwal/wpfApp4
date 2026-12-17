using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Zx80;

/// <summary>
/// ZX80 I/O port decode, ported 1:1 from the source machine's ports (E:\emulators\personal-002,
/// minus its A0 gate on the cassette output — see below). Port address decoding is partial — real
/// hardware only looks at A0 (and A8-A15 for the keyboard row select), not the full 16-bit address —
/// so this deliberately ignores every other bit rather than emulating a full decoder.
///
/// <para><see cref="SyncActive"/> is kept because it is a documented real hardware signal (a port
/// read with A0 clear starts it, the next port write ends it); nothing in this machine reads it —
/// scanline flushing happens on the HALT-exit interrupt pump instead, because the ROM's idle
/// keyboard-scan loop reads the same port constantly while just waiting for a key (measured in the
/// source machine: ~3x the true 50 Hz frame rate — not "one line done").</para>
///
/// <para><b>Cassette wiring, checked against the real 4 KB ROM</b> (the source machine's A0 gate on
/// the MIC output would drop every SAVE pulse: its save loop toggles the MIC through
/// <c>OUT ($FF),A</c>, ROM 0x01D6 — A0 set). The LOAD edge routines read the EAR with
/// <c>IN A,($FE)</c> followed by <c>RLA</c>/<c>RLA RLA</c> (ROM 0x020C-0x0213, 0x0224-0x0236) — both
/// land bit 7 in carry, so the EAR sits on bit 7, the same line the ZX81 uses (the source machine
/// guessed bit 6; its ROM-level LOAD was never exercised). The <c>RRA</c> after the same IN (ROM
/// 0x01BE) is not the EAR: with the row select held at 0x7F it samples the SPACE key of row 7 — the
/// break key that aborts LOAD/SAVE.</para>
/// </summary>
public sealed class Zx80Ports : IPortBus
{
    /// <summary>EAR (cassette input) on data bit 7 of the port read.</summary>
    public const int EarBit = 0x80;

    /// <summary>MIC (cassette output) on data bit 3 of the port write.</summary>
    public const int MicBit = 0x08;

    private readonly Zx80Keyboard _keyboard;
    private readonly Func<bool>? _earInput;
    private readonly Action<bool>? _micOutput;

    public Zx80Ports(Zx80Keyboard keyboard, Func<bool>? earInput = null, Action<bool>? micOutput = null)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        _keyboard = keyboard;
        _earInput = earInput;
        _micOutput = micOutput;
    }

    /// <summary>True from the last port read with A0 clear until the next port write.</summary>
    public bool SyncActive { get; private set; }

    public byte In(ushort port)
    {
        if ((port & 1) == 0)
        {
            SyncActive = true;
            // The SAVE loop alternates OUT ($FF),A at 0x01D6 and IN A,($FE) at 0x01DE.
            _micOutput?.Invoke(false);
        }

        // Bit 5 high, the 5 keyboard column bits active low; the EAR line replaces bit 7 — idle high
        // (the same value the no-tape default read), pulsing while the deck plays.
        byte value = (byte)(0x20 | _keyboard.ReadColumns((byte)(port >> 8)));
        if (_earInput?.Invoke() == true)
        {
            value |= EarBit;
        }

        return value;
    }

    public void Out(ushort port, byte value)
    {
        SyncActive = false;
        // The MIC latch is not address-gated: the ROM's save loop pulses it through OUT ($FF),A.
        _micOutput?.Invoke((value & MicBit) != 0);
    }

    public void Reset() => SyncActive = false;
}
