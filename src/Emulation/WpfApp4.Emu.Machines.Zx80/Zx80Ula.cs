using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Machines.Zx80;

/// <summary>
/// ZX80 video generation, driven from the bus's M1 opcode-fetch observer (<see cref="Zx80Bus"/>
/// implements <see cref="WpfApp4.Emu.Cpu.Z80.IZ80OpcodeFetchObserver"/> and calls
/// <see cref="CollectDisplayByte"/> for every display byte it substitutes with a NOP).
/// Mechanics ported from the working personal-002 machine, verified against CLK's ZX8081
/// implementation rather than guessed:
///
/// <list type="bullet">
/// <item>The ROM's display routine points PC into the display file's mirror above 0x8000 and lets
/// the CPU "execute" it. A fetched byte with bit 6 clear is display data: replaced with a NOP, its
/// low 6 bits (the character code) plus the current scanline-within-row (0-7) address into the
/// character-generator table living in the ROM itself — at <c>(I &lt;&lt; 8) &amp; 0xFE00</c>. A
/// byte with bit 6 set is left alone and actually executes — this is how a display line ends: the
/// ZX80 newline character code is 0x76, which is also the Z80 HALT opcode, by deliberate design.</item>
/// <item>Bit 7 of the display byte selects inverse video (XOR the glyph row with 0xFF when clear).</item>
/// </list>
///
/// <para><b>Row/scanline position is driven by the ROM's own B register, not a counted timer.</b>
/// The ROM's row counter (B, decremented once per real row: 0x19 during the border, 24 down to 1
/// for the 24 content rows) is directly readable off the CPU at zero cost — using it instead of
/// counting scanlines makes row placement self-correcting: it is always exactly wherever the ROM
/// itself currently is, with nothing to drift. <see cref="FlushScanline"/> fires on every
/// Halted→not-Halted transition (the ROM's own cue that one TV scanline just finished — the
/// interrupt pump is HALT-only by design, see <see cref="Zx80CpuPump"/>).</para>
/// </summary>
// perf-reviewed 2026-12-13: glyph decode is three integer ops into a preallocated 32-byte
// scanline; no allocations on the fetch path. Measured via Zx80PerformanceTests (Release):
// hot path best-of-five allocates 0 bytes (see the bus marker for the frame timing).
public sealed class Zx80Ula
{
    private readonly byte[] _rom;
    private readonly Zx80Bus _bus;
    private readonly byte[] _scanline = new byte[Zx80Display.Width / 8];
    private int _scanlineColumn;

    /// <summary>The ROM's own row register (B) as of the scanline most recently flushed — used to
    /// detect "a new row just started" so <see cref="_scanlinesThisRow"/> resets exactly when the
    /// ROM's own per-row countdown does, regardless of how long any given row takes.</summary>
    private byte _lastRowCounter = 0xFF; // sentinel: never seen a flush yet

    /// <summary>Scanlines flushed since <see cref="_lastRowCounter"/> last changed. Doubles as the
    /// glyph scanline-within-row index and, past 8, as the guard that ignores the ROM's trailing
    /// idle-loop halts (which keep reporting the same B as the last real content row) instead of
    /// mistaking them for more picture data.</summary>
    private int _scanlinesThisRow;

    private long _videoBytesProcessed;
    private long _flushCount;

    public Zx80Ula(byte[] rom, byte[] ram, Zx80Bus bus)
    {
        _rom = rom;
        _bus = bus;
    }

    /// <summary>Current scanline within a character cell (0-7) — the index into the 8-row glyph
    /// table used by <see cref="CollectDisplayByte"/>. Tracks <see cref="_scanlinesThisRow"/>,
    /// which resets exactly when the ROM's own row register changes, not on a fixed timer.</summary>
    public byte LineCounter => (byte)(_scanlinesThisRow & 0x07);

    public int ScanlineLength => _scanline.Length;

    public int ScanlineColumn => _scanlineColumn;

    public byte LastRowCounter => _lastRowCounter;

    public int ScanlinesThisRow => _scanlinesThisRow;

    /// <summary>Number of display-file bytes decoded into a glyph row so far. Diagnostic only —
    /// confirms the M1 hook's video path actually runs, not just the "not in range" fallthrough.</summary>
    public long VideoBytesProcessed => _videoBytesProcessed;

    /// <summary>Diagnostic: how many times <see cref="FlushScanline"/> has fired.</summary>
    public long FlushCount => _flushCount;

    /// <summary>Handles one M1 fetch resolved as display data (bit 6 clear) by the bus: draws the
    /// glyph row for this character cell into the scanline buffer. The bus has already substituted
    /// the NOP the CPU will execute; this only turns the byte into pixels.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CollectDisplayByte(byte code)
    {
        ushort videoAddress = (ushort)(_bus.CharacterPage() | ((code & 0x3F) << 3) | LineCounter);
        byte glyphRow = videoAddress < _rom.Length ? _rom[videoAddress] : (byte)0xFF;
        byte pixels = (code & 0x80) != 0 ? glyphRow : (byte)~glyphRow;

        if ((uint)_scanlineColumn < (uint)_scanline.Length)
        {
            _scanline[_scanlineColumn] = pixels;
        }

        _scanlineColumn++;
        _videoBytesProcessed++;
    }

    /// <summary>Called on every Halted→not-Halted transition by <see cref="Zx80CpuPump"/> — the
    /// ROM's own cue that one TV scanline just finished. The interrupt pump is HALT-only, not
    /// periodic: an earlier periodic trigger raced the ROM's own HALT-driven video loop and
    /// double-decremented its row countdown (root-caused via ROM disassembly in the source
    /// machine; kept as a design note here).</summary>
    /// <param name="rowCounter">The ROM's B register as it was for the scanline that just
    /// finished — sampled by the caller <i>before</i> stepping the CPU, since the ROM's own ISR
    /// (which runs as part of that step) already advances B to the next row before control
    /// returns here.</param>
    public void FlushScanline(byte rowCounter)
    {
        if (rowCounter != _lastRowCounter)
        {
            _lastRowCounter = rowCounter;
            _scanlinesThisRow = 0;
        }

        // B==0x19 (25) is the top border/vsync row (56 scanlines on real hardware) — not picture
        // data. B in 1..24 are the 24 real content rows; the ROM's first D-FILE line (the edit line
        // with its cursor) is drawn at the bottom of the screen, so the row index counts upward as
        // B counts down. Once 8 scanlines have been seen for the
        // current B, anything further is the ROM's trailing idle-loop gap between passes (which
        // keeps reporting the last row's B without actually redrawing it) — ignored, not redrawn.
        if (rowCounter is >= 1 and <= 24 && _scanlinesThisRow < 8)
        {
            int contentRow = (24 - rowCounter) * 8 + _scanlinesThisRow;
            WriteScanlineToDisplay(contentRow);
        }

        Array.Clear(_scanline);
        _scanlineColumn = 0;
        _scanlinesThisRow++;
        _flushCount++;
    }

/// <summary>Writes the finished scanline into the display surface.</summary>
    private void WriteScanlineToDisplay(int contentRow) => _bus.Display.WriteScanline(contentRow, _scanline);

    public void Reset()
    {
        Array.Clear(_scanline);
        _scanlineColumn = 0;
        _lastRowCounter = 0xFF;
        _scanlinesThisRow = 0;
        _videoBytesProcessed = 0;
        _flushCount = 0;
    }

    public Zx80UlaState CaptureState() => new(
        _scanlineColumn,
        _lastRowCounter,
        _scanlinesThisRow,
        _videoBytesProcessed,
        _flushCount,
        (byte[])_scanline.Clone());

    public void RestoreState(Zx80UlaState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Scanline.Length != _scanline.Length)
        {
            throw new InvalidDataException("Invalid ZX80 ULA state.");
        }

        _scanlineColumn = state.ScanlineColumn;
        state.Scanline.CopyTo(_scanline, 0);
        _lastRowCounter = state.LastRowCounter;
        _scanlinesThisRow = state.ScanlinesThisRow;
        _videoBytesProcessed = state.VideoBytes;
        _flushCount = state.FlushCount;
    }
}

/// <summary>Snapshot of the ULA's video state, part of <see cref="Zx80MachineState"/>.</summary>
public sealed record Zx80UlaState(
    int ScanlineColumn,
    byte LastRowCounter,
    int ScanlinesThisRow,
    long VideoBytes,
    long FlushCount,
    byte[] Scanline);
