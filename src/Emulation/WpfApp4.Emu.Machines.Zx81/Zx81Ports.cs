using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>
/// ZX81 I/O port decode, ported 1:1 from the source machine (minus the cassette hooks — this scope
/// has no tape deck, so the EAR bit reads low exactly like its no-tape default and no motor logic
/// exists). Port address decoding is partial — real hardware only looks at A0/A1 (and the
/// row-select high byte for the keyboard), not the full 16-bit address — so this deliberately
/// ignores every other bit rather than emulating a full decoder.
///
/// <para>Unlike the ZX80, a read carries no "sync active" bookkeeping: the ZX81's display timing is
/// driven entirely by the NMI/R-wrap two-tier mechanism in <see cref="Zx81Ula"/>, not by port-read
/// edges. A write's only job is toggling the NMI generator: address bit 0 clear enables it, bit 1
/// clear disables it (the real ROM writes <c>OUT ($FE),A</c> to enable and <c>OUT ($FD),A</c> to
/// disable — confirmed against the annotated ROM disassembly in the source project).</para>
/// </summary>
public sealed class Zx81Ports : IPortBus
{
    private readonly Zx81Keyboard _keyboard;
    private readonly Zx81Ula _ula;

    public Zx81Ports(Zx81Keyboard keyboard, Zx81Ula ula)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        ArgumentNullException.ThrowIfNull(ula);
        _keyboard = keyboard;
        _ula = ula;
    }

    public byte In(ushort port)
    {
        // 0x60 base bits (5, 6 read high) + the 5 keyboard column bits, active low; without a tape
        // deck the EAR input bit 7 reads low, exactly like the source machine's no-tape default.
        return (byte)(0x60 | _keyboard.ReadColumns((byte)(port >> 8)));
    }

    public void Out(ushort port, byte value)
    {
        if ((port & 1) == 0)
        {
            _ula.EnableNmi();
        }

        if ((port & 2) == 0)
        {
            _ula.DisableNmi();
        }
    }
}
