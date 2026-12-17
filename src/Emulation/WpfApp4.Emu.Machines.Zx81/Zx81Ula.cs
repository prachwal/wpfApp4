using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>
/// ZX81 video generation — a genuine two-tier mechanism (found via the annotated ROM disassembly in
/// the source project, verified there against the real ROM, not guessed):
///
/// <list type="bullet">
/// <item><b>Border tier, driven by NMI.</b> While <see cref="NmiEnabled"/> (toggled by port writes —
/// see <see cref="Zx81Ports"/>), the machine's pump fires an NMI every 207 T-states (~3.25 MHz /
/// 15,625 PAL lines per second). The ROM's own handler just counts border lines in the shadow
/// accumulator and returns; this class's only job for that tier is exposing the enable state.</item>
/// <item><b>Content tier, driven by a real maskable INT.</b> Structurally identical to ZX80's
/// 0x0038 handler (DEC C scanline-in-row / POP HL,DEC B next-row / EI / JP (HL) walking the display
/// file as fake opcodes), but triggered differently: ZX80 relies on the CPU reaching a real HALT,
/// ZX81 on the Z80's R register wrapping 0xFF→0x80 — real ULA hardware watches R on the refresh bus
/// and asserts INT exactly on that transition (only R's low 7 bits auto-increment per M1 fetch; bit
/// 7 sticks from the last LD R,A). The pump detects the wrap and requests the interrupt.</item>
/// </list>
///
/// <para><b>Row/scanline position is driven by the ROM's own B register</b> — same proven design as
/// the ZX80 ULA, ported verbatim: the ROM's row counter (B, 0x19 during the border, 24 down to 1 for
/// the 24 content rows) is sampled by the pump <i>before</i> the step whose interrupt ends the
/// scanline, since the ROM's own ISR advances B as part of that very step. Character decoding
/// (bit-6 NOP-inject, <c>I</c>-register glyph lookup at <c>(I &lt;&lt; 8) &amp; 0xFE00</c>, bit-7
/// inverse video) is identical to ZX80's mechanism — same ULA family, same trick.</para>
/// </summary>
// perf-reviewed 2026-12-13: glyph decode is three integer ops into a preallocated 32-byte
// scanline; no allocations on the fetch path. Measured via Zx81PerformanceTests (Release):
// hot path best-of-five allocates 0 bytes (see the bus marker for the frame timing).
public sealed class Zx81Ula
{
    private readonly byte[] _rom;
    private readonly Zx81Bus _bus;
    private readonly byte[] _scanline = new byte[Zx81Display.Width / 8];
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

    public Zx81Ula(byte[] rom, byte[] ram, Zx81Bus bus)
    {
        _rom = rom;
        _bus = bus;
    }

    /// <summary>True while the NMI generator is enabled (border tier active) — toggled by
    /// <see cref="Zx81Ports"/> on port writes, read by <see cref="Zx81CpuPump"/> to decide whether
    /// to keep firing periodic NMIs.</summary>
    public bool NmiEnabled { get; private set; }

    public void EnableNmi() => NmiEnabled = true;

    public void DisableNmi() => NmiEnabled = false;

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

    /// <summary>Called by <see cref="Zx81CpuPump"/> whenever it detects the R-register 0x7F→0x00
    /// wrap that the real ULA turns into the content-row interrupt.</summary>
    /// <param name="rowCounter">The ROM's B register as it was for the scanline that just
    /// finished — sampled by the caller <i>before</i> stepping the CPU, since the ROM's own ISR
    /// (which runs as part of the next step) already advances B to the next row.</param>
    public void FlushScanline(byte rowCounter)
    {
        if (rowCounter != _lastRowCounter)
        {
            _lastRowCounter = rowCounter;
            _scanlinesThisRow = 0;
        }

        // B==0x19 (25) is the top border/vsync row — not picture data. B in 1..24 are the 24 real
        // content rows; the ROM's first D-FILE line (the edit line with its cursor) is drawn at the
        // bottom of the screen, so the row index counts upward as B counts down. Once 8 scanlines
        // have been seen for the current B, anything further is the ROM's trailing idle-loop gap
        // (which keeps reporting the last row's B without actually redrawing it) — ignored, not
        // redrawn. Keeping _scanlinesThisRow at 0 outside 1..24 (e.g. after the 1-line B==0x19
        // border) and capped at 8 ensures LineCounter is 0 when the next content row begins.
        if (rowCounter is >= 1 and <= 24)
        {
            if (_scanlinesThisRow < 8)
            {
                int contentRow = (24 - rowCounter) * 8 + _scanlinesThisRow;
                WriteScanlineToDisplay(contentRow);
                _scanlinesThisRow++;
            }
        }
        else
        {
            _scanlinesThisRow = 0;
        }

        Array.Clear(_scanline);
        _scanlineColumn = 0;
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
        NmiEnabled = false;
    }

    public Zx81UlaState CaptureState() => new(
        NmiEnabled,
        _scanlineColumn,
        _lastRowCounter,
        _scanlinesThisRow,
        _videoBytesProcessed,
        _flushCount,
        (byte[])_scanline.Clone());

    public void RestoreState(Zx81UlaState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Scanline.Length != _scanline.Length)
        {
            throw new InvalidDataException("Invalid ZX81 ULA state.");
        }

        NmiEnabled = state.NmiEnabled;
        _scanlineColumn = state.ScanlineColumn;
        state.Scanline.CopyTo(_scanline, 0);
        _lastRowCounter = state.LastRowCounter;
        _scanlinesThisRow = state.ScanlinesThisRow;
        _videoBytesProcessed = state.VideoBytes;
        _flushCount = state.FlushCount;
    }
}

/// <summary>Snapshot of the ULA's video state, part of <see cref="Zx81MachineState"/>.</summary>
public sealed record Zx81UlaState(
    bool NmiEnabled,
    int ScanlineColumn,
    byte LastRowCounter,
    int ScanlinesThisRow,
    long VideoBytes,
    long FlushCount,
    byte[] Scanline);
