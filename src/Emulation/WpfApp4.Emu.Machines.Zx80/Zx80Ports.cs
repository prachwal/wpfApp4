using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Zx80;

/// <summary>
/// ZX80 I/O port decode, ported 1:1 from the source machine (minus the cassette hooks — this scope
/// has no tape deck). Port address decoding is partial — real hardware only looks at A0 (and A8-A15
/// for the keyboard row select), not the full 16-bit address — so this deliberately ignores every
/// other bit rather than emulating a full decoder.
///
/// <para><see cref="SyncActive"/> is kept because it is a documented real hardware signal (a port
/// read with A0 clear starts it, the next port write ends it); nothing in this machine reads it —
/// scanline flushing happens on the HALT-exit interrupt pump instead, because the ROM's idle
/// keyboard-scan loop reads the same port constantly while just waiting for a key (measured in the
/// source machine: ~3x the true 50 Hz frame rate — not "one line done").</para>
/// </summary>
public sealed class Zx80Ports : IPortBus
{
    private readonly Zx80Keyboard _keyboard;

    public Zx80Ports(Zx80Keyboard keyboard)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        _keyboard = keyboard;
    }

    /// <summary>True from the last port read with A0 clear until the next port write.</summary>
    public bool SyncActive { get; private set; }

    public byte In(ushort port)
    {
        if ((port & 1) == 0)
        {
            SyncActive = true;
        }

        // 0xA0 base bits (5, 7 read high) + the 5 keyboard column bits, active low; without a tape
        // deck the EAR input bit 6 reads low, exactly like the source machine's no-tape default.
        return (byte)(0xA0 | _keyboard.ReadColumns((byte)(port >> 8)));
    }

    public void Out(ushort port, byte value)
    {
        SyncActive = false;
        // No cassette in scope: a write only ends the sync window.
    }

    public void Reset() => SyncActive = false;
}
