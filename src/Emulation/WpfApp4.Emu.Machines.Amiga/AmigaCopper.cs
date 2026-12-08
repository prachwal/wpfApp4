namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaCopperSnapshot(uint List1, uint List2, uint Pc, bool Danger, bool Stopped);

/// <summary>
/// OCS Copper (Amiga Hardware Reference Manual, chapter 2): MOVE, WAIT and SKIP against the beam position.
/// The machine runs it twice per line, before and after the line is drawn, so a change affects whole lines.
/// </summary>
// ponytail: horizontal time is only what WAIT needs (4 colour clocks per instruction, no DMA slot arbitration),
// and the blitter-finished bit is ignored while there is no blitter.
public sealed class AmigaCopper
{
    /// <summary>Colour clocks on a PAL line.</summary>
    public const int LineClocks = 227;
    private const int LastWaitPosition = 0xE2;

    private uint _list1, _list2, _pc;
    private bool _danger, _stopped;
    private int _horizontal;

    /// <summary>Handles COPCON, COP1LC, COP2LC and the two jump strobes; false for any other register.</summary>
    public bool WriteRegister(ushort offset, ushort value)
    {
        switch (offset)
        {
            case 0x02E: _danger = (value & 2) != 0; return true;
            case 0x080: _list1 = (_list1 & 0xFFFF) | ((uint)(value & 7) << 16); return true;
            case 0x082: _list1 = (_list1 & 0xFFFF0000) | (uint)(value & 0xFFFE); return true;
            case 0x084: _list2 = (_list2 & 0xFFFF) | ((uint)(value & 7) << 16); return true;
            case 0x086: _list2 = (_list2 & 0xFFFF0000) | (uint)(value & 0xFFFE); return true;
            case 0x088: _pc = _list1; _stopped = false; return true;
            case 0x08A: _pc = _list2; _stopped = false; return true;
            default: return false;
        }
    }

    /// <summary>Vertical blank: the list starts again from COP1LC.</summary>
    public void Restart() { _pc = _list1; _stopped = false; }

    public void StartLine() => _horizontal = 0;

    // perf-reviewed 2026-12-08: no allocation; a waiting list costs one fetch and one compare per call.
    public void Run(ReadOnlySpan<byte> chipRam, int line, int untilHorizontal, AmigaCustomChips custom)
    {
        int mask = chipRam.Length - 1;
        while (!_stopped && _horizontal < untilHorizontal)
        {
            int at = (int)_pc & mask;
            int first = (chipRam[at] << 8) | chipRam[(at + 1) & mask];
            int second = (chipRam[(at + 2) & mask] << 8) | chipRam[(at + 3) & mask];
            if ((first & 1) == 0)
            {
                ushort register = (ushort)(first & 0x1FE);
                if (register < 0x40 || (register < 0x80 && !_danger)) { _stopped = true; return; }
                _pc += 4;
                _horizontal += 4;
                custom.WriteRegister(register, (ushort)second); // may jump the Copper, so after the advance
            }
            else if ((second & 1) == 0)
            {
                int position = _horizontal;
                while (position <= LastWaitPosition && !Reached(first, second, line, position)) position += 2;
                if (position > LastWaitPosition) return; // not on this line
                if (position >= untilHorizontal) return; // later on this line
                _pc += 4;
                // Waking and fetching again takes long enough that a wait at the end of line 255 resumes on line 256.
                _horizontal = position + 6;
            }
            else
            {
                _pc += Reached(first, second, line, _horizontal) ? 8u : 4u;
                _horizontal += 4;
            }
        }
    }

    public AmigaCopperSnapshot Capture() => new(_list1, _list2, _pc, _danger, _stopped);
    public void Restore(AmigaCopperSnapshot snapshot) =>
        (_list1, _list2, _pc, _danger, _stopped) = (snapshot.List1, snapshot.List2, snapshot.Pc, snapshot.Danger, snapshot.Stopped);
    public void Reset() { _list1 = _list2 = _pc = 0; _danger = _stopped = false; _horizontal = 0; }

    // V8 cannot be compared and V7 cannot be masked, hence the fixed 0x80.
    private static bool Reached(int first, int second, int line, int horizontal)
    {
        int verticalMask = ((second >> 8) & 0x7F) | 0x80;
        int beam = line & verticalMask, wanted = (first >> 8) & verticalMask;
        return beam > wanted || (beam == wanted && (horizontal & second & 0xFE) >= (first & second & 0xFE));
    }
}
