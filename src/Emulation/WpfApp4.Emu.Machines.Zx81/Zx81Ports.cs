using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.ZxSpectrum;

namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>
/// ZX81 I/O port decode, ported 1:1 from the source machine's ports (E:\emulators\personal-002,
/// minus its A0 gate on the cassette output — see below). Port address decoding is partial — real
/// hardware only looks at a couple of low address bits, not the full 16-bit address — so this
/// deliberately ignores every other bit rather than emulating a full decoder.
///
/// <para>Unlike the ZX80, a read carries no "sync active" bookkeeping: the ZX81's display timing is
/// driven entirely by the NMI/R-wrap two-tier mechanism in <see cref="Zx81Ula"/>, not by port-read
/// edges. A write's jobs are toggling the NMI generator (address bit 0 clear enables it, bit 1
/// clear disables it — the real ROM writes <c>OUT ($FE),A</c> to enable and <c>OUT ($FD),A</c> to
/// disable — confirmed against the annotated ROM disassembly in the source project) and latching
/// the MIC output.</para>
///
/// <para><b>Cassette wiring.</b> The EAR input sits on data bit 7 of the port read (the source
/// machine's mapping; the LOAD edge routines land bit 7 in carry — <c>IN A,($FE)</c> then
/// <c>RLA RLA</c>, ROM 0x0352-0x035B — and the <c>RRA</c> before them samples the break key of the
/// 0x7F-selected row, not the tape). The MIC output is data bit 3 latched from <b>every</b> port
/// write, deliberately not gated on A0: the ROM's SAVE toggles the MIC through
/// <c>OUT ($FD),A</c> (A0 set, ROM 0x0218) as well as <c>OUT ($FE),A</c> (0x0214), and the source
/// machine's A0 gate would drop every other pulse of the save waveform.</para>
/// </summary>
public sealed class Zx81Ports : IPortBus
{
    /// <summary>EAR (cassette input) on data bit 7 of the port read.</summary>
    public const int EarBit = 0x80;

    /// <summary>MIC (cassette output) on data bit 3 of the port write.</summary>
    public const int MicBit = 0x08;

    private readonly Zx81Keyboard _keyboard;
    private readonly Zx81Ula _ula;
    private readonly Func<bool>? _earInput;
    private readonly Action<bool>? _micOutput;

    public ZxPrinter? ZxPrinter { get; set; }

    public Zx81Ports(Zx81Keyboard keyboard, Zx81Ula ula, Func<bool>? earInput = null, Action<bool>? micOutput = null)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        ArgumentNullException.ThrowIfNull(ula);
        _keyboard = keyboard;
        _ula = ula;
        _earInput = earInput;
        _micOutput = micOutput;
    }

    public byte In(ushort port)
    {
        if ((port & 1) == 0)
        {
            // The SAVE pulse loop at 0x0329 calls the IN A,($FE) at 0x0F48 between pulses.
            _micOutput?.Invoke(false);
        }

        // 0x60 base bits (5, 6 read high) + the 5 keyboard column bits, active low; the EAR input
        // line replaces bit 7 — idle low exactly like the source machine's no-tape default.
        byte value = (byte)(0x60 | _keyboard.ReadColumns((byte)(port >> 8)));
        if (_earInput?.Invoke() == true)
        {
            value |= EarBit;
        }

        if (ZxPrinter is { } printer && printer.TryRead(port, out byte pv))
        {
            // Bit 6 = 0 signals the ZX Printer is attached, alongside bit 7 (paper) and bit 0 (encoder).
            value = (byte)((value & 0x3E) | (pv & 0xC1));
        }

        return value;
    }

    public void Out(ushort port, byte value)
    {
        if (ZxPrinter is { } printer && printer.TryWrite(port, value))
        {
            return;
        }

        if ((port & 1) == 0)
        {
            _ula.EnableNmi();
        }

        if ((port & 2) == 0)
        {
            _ula.DisableNmi();
        }

        // The MIC latch is not address-gated: the ROM's save loop pulses it through $FD writes too.
        _micOutput?.Invoke((value & MicBit) != 0);
    }
}
