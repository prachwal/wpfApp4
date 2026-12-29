using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaCopperSnapshot(uint List1, uint List2, uint Pc, bool Danger, bool Stopped, bool Waiting = false, ushort WaitFirst = 0, ushort WaitSecond = 0);

/// <summary>
/// OCS Copper (Amiga Hardware Reference Manual, chapter 2): MOVE, WAIT and SKIP against the beam position.
/// Video-register writes during the visible scanline flush Denise up to the write's horizontal position.
/// </summary>
// ponytail: horizontal time is only what WAIT needs (4 colour clocks per instruction, no DMA slot arbitration);
// the blitter-finished bit is only a busy flag (see AmigaBlitter), not the blitter's real completion point.
public sealed class AmigaCopper
{
    /// <summary>Colour clocks on a PAL line.</summary>
    public const int LineClocks = 227;
    private const int LastWaitPosition = 0xE2;

    private uint _list1, _list2, _pc;
    private bool _danger, _stopped, _waiting;
    private int _waitFirst, _waitSecond;
    private int _horizontal;
    internal int LastRunDmaSlots { get; private set; }
    internal bool IsIdleForRestOfLine(int line, bool blitterBusy) =>
        _stopped || (_waiting && (((_waitSecond & 0x8000) == 0 && blitterBusy) || !Reached(_waitFirst, _waitSecond, line, LastWaitPosition)));

    /// <summary>Handles COPCON, COP1LC, COP2LC and the two jump strobes; false for any other register.</summary>
    public bool WriteRegister(ushort offset, ushort value)
    {
        switch (offset)
        {
            case 0x02E: _danger = (value & 2) != 0; return true;
            case 0x080: _list1 = (_list1 & 0xFFFF) | ((uint)(value & 0x1F) << 16); return true;
            case 0x082: _list1 = (_list1 & 0xFFFF0000) | (uint)(value & 0xFFFE); return true;
            case 0x084: _list2 = (_list2 & 0xFFFF) | ((uint)(value & 0x1F) << 16); return true;
            case 0x086: _list2 = (_list2 & 0xFFFF0000) | (uint)(value & 0xFFFE); return true;
            case 0x088: _pc = _list1; _stopped = false; _waiting = false; return true;
            case 0x08A: _pc = _list2; _stopped = false; _waiting = false; return true;
            default: return false;
        }
    }

    /// <summary>Vertical blank: the list starts again from COP1LC.</summary>
    public void Restart() { _pc = _list1; _stopped = false; _waiting = false; }

    public void StartLine() { _horizontal = 0; LastRunDmaSlots = 0; }

    // perf-reviewed 2026-12-27: no allocation; a waiting list latches IR1/IR2 once and skips Chip RAM fetches while asleep.
    public void Run(ReadOnlySpan<byte> chipRam, int line, int untilHorizontal, AmigaCustomChips custom) =>
        RunCore(chipRam, line, untilHorizontal, custom, flushDenise: false);

    internal void RunVisible(ReadOnlySpan<byte> chipRam, int line, int untilHorizontal, AmigaCustomChips custom) =>
        RunCore(chipRam, line, untilHorizontal, custom, flushDenise: true);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void RunCore(ReadOnlySpan<byte> chipRam, int line, int untilHorizontal, AmigaCustomChips custom, bool flushDenise)
    {
        int mask = chipRam.Length - 1;
        while (!_stopped && _horizontal < untilHorizontal)
        {
            if (_waiting)
            {
                if (!TryWake(_waitFirst, _waitSecond, line, untilHorizontal, custom)) return;
                _waiting = false;
                continue;
            }
            int at = (int)_pc & mask;
            int first = (chipRam[at] << 8) | chipRam[(at + 1) & mask];
            int second = (chipRam[(at + 2) & mask] << 8) | chipRam[(at + 3) & mask];
            if ((first & 1) == 0)
            {
                ushort register = (ushort)(first & 0x1FE);
                if (register < 0x40 || (register < 0x80 && !_danger)) { _stopped = true; return; }
                _pc += 4;
                _horizontal = custom.AdvanceCopperHorizontal(line, _horizontal, 2);
                LastRunDmaSlots += 2;
                if (flushDenise && IsVideoRegister(register)) custom.OnCopperVideoWrite(chipRam, _horizontal);
                custom.WriteRegister(register, (ushort)second); // may jump the Copper, so after the advance
            }
            else if ((second & 1) == 0)
            {
                // OCS Copper latches IR1/IR2 once and sleeps without re-fetching Chip RAM until the beam (and blitter if BFD=0)
                // satisfies the wait, or VBlank/COPJMP restarts it (HRM, chapter 2).
                _pc += 4;
                LastRunDmaSlots += 2;
                if (!TryWake(first, second, line, untilHorizontal, custom))
                {
                    _waiting = true;
                    _waitFirst = first;
                    _waitSecond = second;
                    return;
                }
            }
            else
            {
                // SKIP obeys BFD like WAIT: a busy blitter with BFD = 0 means no match.
                bool blockedByBlitter = custom.Blitter.Busy && (second & 0x8000) == 0;
                _pc += Reached(first, second, line, _horizontal) && !blockedByBlitter ? 8u : 4u;
                _horizontal = custom.AdvanceCopperHorizontal(line, _horizontal, 2);
                LastRunDmaSlots += 2;
            }
        }
    }

    private bool TryWake(int first, int second, int line, int untilHorizontal, AmigaCustomChips custom)
    {
        if (!Reached(first, second, line, LastWaitPosition)) return false;
        // BFD = 0 also waits for the blitter to be idle: a busy blitter means no match on this line.
        int position = _horizontal;
        while (position <= LastWaitPosition && !Reached(first, second, line, position)) position += 2;
        if (position > LastWaitPosition) return false; // not on this line
        if (position >= untilHorizontal) return false; // later on this line
        if ((second & 0x8000) == 0 && custom.Blitter.Busy) return false; // BFD = 0: the wait also needs an idle blitter; retried later
        // Mid-line WAIT wakes in 2 colour clocks (exact for multiplexed sprites); end-of-line $DE+ keeps the 6-clock wrap into line 256.
        _horizontal = position >= 0xDE ? position + 6 : position + 2;
        return true;
    }

    public AmigaCopperSnapshot Capture() => new(_list1, _list2, _pc, _danger, _stopped, _waiting, (ushort)_waitFirst, (ushort)_waitSecond);
    public void Restore(AmigaCopperSnapshot snapshot) =>
        (_list1, _list2, _pc, _danger, _stopped, _waiting, _waitFirst, _waitSecond) =
            (snapshot.List1, snapshot.List2, snapshot.Pc, snapshot.Danger, snapshot.Stopped, snapshot.Waiting, snapshot.WaitFirst, snapshot.WaitSecond);
    public void Reset() { _list1 = _list2 = _pc = 0; _danger = _stopped = _waiting = false; _waitFirst = _waitSecond = 0; _horizontal = 0; LastRunDmaSlots = 0; }

    // V8 cannot be compared and V7 cannot be masked, hence the fixed 0x80.
    private static bool Reached(int first, int second, int line, int horizontal)
    {
        int verticalMask = ((second >> 8) & 0x7F) | 0x80;
        int beam = line & verticalMask, wanted = (first >> 8) & verticalMask;
        return beam > wanted || (beam == wanted && (horizontal & second & 0xFE) >= (first & second & 0xFE));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsVideoRegister(ushort register) => register switch
    {
        >= 0x180 and <= 0x1BE => true, // COLOR00-COLOR31
        >= 0x120 and <= 0x17E => true, // SPRxPT, SPRxPOS/CTL/DATA/DATB
        >= 0x0E0 and <= 0x0FE => true, // BPL1PT-BPL8PT
        0x08E or 0x090 or 0x092 or 0x094 or 0x096 or 0x098 or 0x100 or 0x102 or 0x104 or 0x106 or 0x108 or 0x10A or 0x10C or 0x10E or 0x1E4 or 0x1FC => true,
        _ => false
    };
}
