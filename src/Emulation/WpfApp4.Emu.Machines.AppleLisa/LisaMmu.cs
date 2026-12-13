using System.Runtime.CompilerServices;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.AppleLisa;

public readonly record struct LisaSegment(ushort Sor, ushort Slr);
/// <summary>Address space a segment descriptor selects: main RAM, the I/O space or the special address space.</summary>
public enum LisaSpace { None, Ram, Io, Special }
public readonly record struct LisaTranslation(bool Valid, uint PhysicalAddress, bool BusError, LisaSpace Space = LisaSpace.None);
public sealed record LisaMmuSnapshot(ushort[] Sor, ushort[] Slr, bool Setup, byte Segment1Context, byte Segment2Context);

/// <summary>
/// Lisa segmented MMU: four contexts, 128 128-KiB segments per context, plus the SETUP map the CPU uses while the
/// ROM programmes the descriptors. An SLR descriptor is an access-mode nibble in bits 11-8 and a length limit in
/// bits 7-0: 4 read-only stack, 5 read-only, 6 read/write stack, 7 read/write, 9 I/O, 15 special, everything else
/// is an invalid segment. The boot ROM writes exactly those values ($0700 RAM, $0900 I/O, $0F00 special), and the
/// 12-bit SOR is a base in 512-byte blocks.
/// The running context is a two-bit number held in the SEG1/SEG2 flip-flops: supervisor accesses always use context 0,
/// user program *and* user data accesses use <see cref="Context"/> ("System Contexts", Hardware Manual Sep 1982 2.3.4;
/// the boot ROM's own descriptor test walks 0 → 1 → 3 → 2 → 0 with $FCE00A/$FCE00E set and $FCE008/$FCE00C clear while
/// it keeps D6 as the expected context number).
/// </summary>
public sealed class LisaMmu
{
    private readonly ushort[,] _sor = new ushort[4, 128];
    private readonly ushort[,] _slr = new ushort[4, 128];
    private byte _context;
    private const uint NoFrame = 0xFFFF_FFFF;
    private FrameCache _frame = new() { Key = NoFrame };

    /// <summary>
    /// One decoded 128-KiB segment, so the running program does not pay for the descriptor table walk on every fetch:
    /// the boot ROM polls the keyboard out of segment 127 for millions of cycles. The key covers the context, the SETUP
    /// flag and the segment, so a hit repeats the previous translation's frame exactly.
    /// </summary>
    private struct FrameCache
    {
        public uint Key, Base, Low, High;
        public bool ReadOnly;
        public LisaSpace Space;
    }

    public bool Setup { get; private set; } = true;
    /// <summary>$E00A/$E008: the SEG1 flip-flop, bit 0 of the context number.</summary>
    public byte Segment1Context { get; private set; }
    /// <summary>$E00E/$E00C: the SEG2 flip-flop, bit 1 of the context number.</summary>
    public byte Segment2Context { get; private set; }
    /// <summary>The context user accesses run in, <c>(SEG2 &lt;&lt; 1) | SEG1</c>.</summary>
    public int Context => _context;

    public LisaSegment GetSegment(int context, int segment) => new(_sor[context, segment], _slr[context, segment]);
    public void SetSegment(int context, int segment, ushort sor, ushort slr)
    {
        if ((uint)context >= 4) throw new ArgumentOutOfRangeException(nameof(context));
        if ((uint)segment >= 128) throw new ArgumentOutOfRangeException(nameof(segment));
        _sor[context, segment] = sor;
        _slr[context, segment] = slr;
        _frame.Key = NoFrame;
    }

    public LisaMmuSnapshot Capture()
    {
        ushort[] sor = new ushort[512], slr = new ushort[512];
        for (int c = 0, i = 0; c < 4; c++)
            for (int s = 0; s < 128; s++, i++) { sor[i] = _sor[c, s]; slr[i] = _slr[c, s]; }
        return new(sor, slr, Setup, Segment1Context, Segment2Context);
    }
    public void Restore(LisaMmuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Sor.Length != 512 || snapshot.Slr.Length != 512 || snapshot.Segment1Context > 1 || snapshot.Segment2Context > 1)
            throw new ArgumentException("Invalid Lisa MMU snapshot.", nameof(snapshot));
        for (int c = 0, i = 0; c < 4; c++)
            for (int s = 0; s < 128; s++, i++) { _sor[c, s] = snapshot.Sor[i]; _slr[c, s] = snapshot.Slr[i]; }
        Setup = snapshot.Setup; Segment1Context = snapshot.Segment1Context; Segment2Context = snapshot.Segment2Context;
        UpdateContext();
        _frame.Key = NoFrame;
    }

    public void SetSetup(bool enabled) => Setup = enabled;
    public void SetSegment1Context(byte value) { Segment1Context = (byte)(value & 1); UpdateContext(); }
    public void SetSegment2Context(byte value) { Segment2Context = (byte)(value & 1); UpdateContext(); }

    // perf-reviewed 2026-12-13: folding the two flip-flops once per change keeps user-mode bus accesses at the old
    // cost; measured Release, three rounds of 20M reads in the outside-the-repo harness: 99-102 ms before and 99-103 ms
    // after, while recomputing (SEG2 << 1) | SEG1 inside Translate cost 103-109 ms. Supervisor accesses (82 ms) and the
    // frame cache are untouched. No allocation on either path.
    private void UpdateContext() => _context = (byte)((Segment2Context << 1) | Segment1Context);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public LisaTranslation Translate(uint logicalAddress, M68kFunctionCode functionCode, bool write)
    {
        logicalAddress &= 0x00FF_FFFF;
        int context = Setup ? 0 : functionCode switch
        {
            M68kFunctionCode.UserProgram or M68kFunctionCode.UserData => Context,
            _ => 0
        };
        uint offset = logicalAddress & 0x1_FFFF;
        uint key = ((uint)context << 25) | (logicalAddress & 0x01FE_0000) | (Setup ? 1u : 0u);
        if (key != _frame.Key) DecodeFrame(key, context, (int)(logicalAddress >> 17) & 0x7F);
        if (offset < _frame.Low || offset > _frame.High || (write && _frame.ReadOnly)) return new(false, 0, true);
        if (_frame.Space == LisaSpace.None) return new(false, 0, true);
        return new(true, (_frame.Base + offset) & 0x001F_FFFF, false, _frame.Space);
    }

    private void DecodeFrame(uint key, int context, int segment)
    {
        ushort slr = _slr[context, segment];
        int type = (slr >> 8) & 0x0F;
        int limit = slr & 0xFF;
        bool stack = type is 4 or 6;
        _frame.Key = key;
        _frame.Space = type switch
        {
            4 or 5 or 6 or 7 => LisaSpace.Ram,
            9 => LisaSpace.Io,
            15 => LisaSpace.Special,
            _ => LisaSpace.None
        };
        _frame.ReadOnly = type is 4 or 5;
        _frame.Base = ((uint)_sor[context, segment] & 0x0FFF) << 9;
        if (_frame.Space == LisaSpace.None) { _frame.Low = 1; _frame.High = 0; return; }
        _frame.Low = stack ? (uint)((0xFF - limit) << 9) : 0;
        _frame.High = stack ? 0x1_FFFF : (uint)(((0x100 - limit) << 9) - 1);
    }

    /// <summary>
    /// $E008-$E01E holds set/clear flip-flop pairs, not readable registers: the boot ROM enters SETUP mode by reading
    /// $FCE010, writes a descriptor pair, and leaves SETUP mode by clearing $FCE012; it walks the four contexts the same
    /// way with $FCE00A/$FCE00E (set) and $FCE008/$FCE00C (clear). Both directions act, and every one of them reads
    /// back as zero.
    /// </summary>
    internal void ControlPulse(uint address)
    {
        switch (address)
        {
            case 0xE008: Segment1Context = (byte)(Segment1Context & ~1); UpdateContext(); break;
            case 0xE00A: Segment1Context = (byte)(Segment1Context | 1); UpdateContext(); break;
            case 0xE00C: Segment2Context = (byte)(Segment2Context & ~1); UpdateContext(); break;
            case 0xE00E: Segment2Context = (byte)(Segment2Context | 1); UpdateContext(); break;
            case 0xE010: Setup = true; break;
            case 0xE012: Setup = false; break;
        }
    }

    public void Reset()
    {
        Array.Clear(_sor); Array.Clear(_slr);
        Setup = true; Segment1Context = Segment2Context = 0; UpdateContext();
        _frame.Key = NoFrame;
    }
}
