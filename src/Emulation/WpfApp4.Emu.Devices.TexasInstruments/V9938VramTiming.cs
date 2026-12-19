using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Devices.V9938;

public sealed record V9938VramTimingState(int Phase, int Line, int CpuDelay, int CpuAddress, int CpuOperation,
    byte CpuData, int CommandStage, byte CommandSource = 0, byte CommandDestination = 0, int FrameLines = 262,
    bool AddressAdvanced = true, int NextOperation = 0, int NextDelay = 0, byte NextData = 0);

public sealed partial class V9938
{
    // Master-clock positions within a 1368-clock line, measured on a V9938.
    // https://openmsx.org/vdp-vram-timing/vdp-timing.html
    private static readonly int[] SpriteSlots = [28, 92, 162, 170, 188, 220, 252, 316, 348, 380,
        444, 476, 508, 572, 604, 636, 700, 732, 764, 828, 860, 892, 956, 988, 1020,
        1084, 1116, 1148, 1212, 1264, 1330];
    // Non-bitmap graphics use the character schedule regardless of the sprite bit.
    // https://openmsx.org/vdp-vram-timing/vdp-timing-2.html
    private static readonly int[] CharacterSlots = [32, 96, 166, 174, 188, 220, 252, 316, 348, 380,
        444, 476, 508, 572, 604, 636, 700, 732, 764, 828, 860, 892, 956, 988, 1020,
        1084, 1116, 1148, 1212, 1268, 1334];
    private static readonly int[] TextSlots = [2, 10, 18, 26, 34, 42, 50, 58, 66, 166, 174, 182, 190,
        198, 206, 214, 222, 312, 408, 504, 600, 696, 792, 888, 984, 1080, 1176, 1206, 1214,
        1222, 1230, 1238, 1246, 1254, 1262, 1270, 1278, 1286, 1294, 1302, 1310, 1318, 1326,
        1336, 1346, 1354, 1362];
    private static readonly int[] BitmapSpritesOffSlots = [6, 14, 22, 30, 38, 46, 54, 62, 70, 78, 86, 94, 102, 110, 118,
        162, 170, 182, 188, 214, 220, 246, 252, 278, 310, 316, 342, 348, 374, 380, 406, 438, 444,
        470, 476, 502, 508, 534, 566, 572, 598, 604, 630, 636, 662, 694, 700, 726, 732, 758, 764,
        790, 822, 828, 854, 860, 886, 892, 918, 950, 956, 982, 988, 1014, 1020, 1046, 1078,
        1084, 1110, 1116, 1142, 1148, 1174, 1206, 1212, 1266, 1274, 1282, 1290, 1298, 1306,
        1314, 1322, 1332, 1342, 1350, 1358, 1366];
    private static readonly int[] BlankSlots = [
        0, 8, 16, 24, 32, 40, 48, 56, 64, 72, 80, 88,
        96, 104, 112, 120, 164, 172, 180, 188, 196, 204, 212, 220,
        228, 236, 244, 252, 260, 268, 276, 292, 300, 308, 316, 324,
        332, 340, 348, 356, 364, 372, 380, 388, 396, 404, 420, 428,
        436, 444, 452, 460, 468, 476, 484, 492, 500, 508, 516, 524,
        532, 548, 556, 564, 572, 580, 588, 596, 604, 612, 620, 628,
        636, 644, 652, 660, 676, 684, 692, 700, 708, 716, 724, 732,
        740, 748, 756, 764, 772, 780, 788, 804, 812, 820, 828, 836,
        844, 852, 860, 868, 876, 884, 892, 900, 908, 916, 932, 940,
        948, 956, 964, 972, 980, 988, 996, 1004, 1012, 1020, 1028, 1036,
        1044, 1060, 1068, 1076, 1084, 1092, 1100, 1108, 1116, 1124, 1132, 1140,
        1148, 1156, 1164, 1172, 1188, 1196, 1204, 1212, 1220, 1228, 1268, 1276,
        1284, 1292, 1300, 1308, 1316, 1324, 1334, 1344, 1352, 1360];
    private int _vramPhase, _vramLine, _cpuDelay, _cpuAddress, _cpuOperation, _commandStage;
    private int _nextCpuOperation, _nextCpuDelay;
    private byte _nextCpuData;
    // openMSX measures 29 clocks from T2 to request registration, then 16 clocks
    // of lookahead. Our Z80 port callback runs one T-state after T2.
    // https://github.com/openMSX/openMSX/blob/master/src/video/VDP.cc
    private const int CpuRegistrationDelay = 29 - 6;
    private const int CpuLookahead = 16;
    private int _frameLines;
    public int FrameLines => _frameLines;
    private int RequestedFrameLines => (_reg[9] & 2) != 0 ? 313 : 262;
    private byte _cpuData, _commandSource, _commandDestination;
    private bool _cpuAddressAdvanced;
    private bool _executingCommand, _sourceValid, _destinationValid;

    // The VRAM grid changes 40 clocks before the visible display boundary.
    // https://github.com/openMSX/openMSX/blob/master/src/video/VDP.hh
    private bool DisplaySlotsActive
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (_reg[1] & 0x40) != 0 && (_vramLine < ScreenHeight
            || (_vramLine == ScreenHeight && _vramPhase < 162)
            || (_vramLine == _frameLines - 1 && _vramPhase >= 162));
    }

    private int[] AccessSlots
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => Mode is 1 or 9 ? TextSlots
            : Mode is not (12 or 16 or 20 or 28) ? CharacterSlots
            : !DisplaySlotsActive ? BlankSlots
            : (_reg[8] & 2) != 0 ? BitmapSpritesOffSlots : SpriteSlots;
    }

    // Measured V9938 slots with sprites or character fetches need two extra
    // clocks of CPU lookahead, except for the two plain slots.
    // https://github.com/openMSX/openMSX/blob/master/src/video/VDPAccessSlots.cc
    private static bool IsLateCpuSlot(int[] slots, int phase) => slots == SpriteSlots ? phase is not (162 or 170)
        : slots == CharacterSlots && phase is not (166 or 174);

    private void RequestCpuVram(int operation, byte data = 0)
    {
        if (_cpuOperation != 0 && _cpuDelay <= CpuLookahead)
        {
            _nextCpuOperation = operation;
            _nextCpuData = data;
            _nextCpuDelay = CpuRegistrationDelay + CpuLookahead;
            return;
        }
        _cpuOperation = operation;
        _cpuAddress = Physical(_address);
        _cpuAddressAdvanced = false;
        _cpuData = data;
        _cpuDelay = CpuRegistrationDelay + CpuLookahead;
    }

    private void CompleteCpuVram(bool late, int nextDelayAtSlot, bool character)
    {
        bool characterWrites = character && _cpuOperation == 2 && _nextCpuOperation == 2;
        // The VRAM address counter is sampled and advanced when the slot is served.
        // https://github.com/openMSX/openMSX/blob/master/src/video/VDP.cc
        int address = _cpuAddressAdvanced ? _cpuAddress : Physical(_address);
        if (_cpuOperation == 1) _readAhead = Vram[address];
        else if (_cpuOperation == 2) Vram[address] = _cpuData;
        if (!_cpuAddressAdvanced) IncrementAddress();
        _cpuOperation = _cpuDelay = 0;
        if (_nextCpuOperation == 0) return;
        // Character-mode writes need a wider buffer margin to match VATT direct
        // writes on a V9938. This is an effective margin, not a measured bus edge.
        // https://aoineko.org/msxgl/index.php?title=VRAM_access_timing
        // Bitmap slots release the buffer around the plain or late slot.
        if (nextDelayAtSlot - CpuLookahead >= (characterWrites ? 16 : late ? -1 : 1))
        {
            _cpuOperation = _nextCpuOperation;
            _cpuDelay = Math.Max(-6, _nextCpuDelay);
            _cpuData = _nextCpuData;
            _cpuAddress = Physical(_address);
            _cpuAddressAdvanced = false;
        }
        _nextCpuOperation = _nextCpuDelay = 0;
        _nextCpuData = 0;
    }

    private void ResetVramTiming()
    {
        _vramPhase = _vramLine = _cpuDelay = _cpuAddress = _cpuOperation = _commandStage = 0;
        _frameLines = 262;
        _cpuData = _commandSource = _commandDestination = 0;
        _cpuAddressAdvanced = false;
        _nextCpuOperation = _nextCpuDelay = 0;
        _nextCpuData = 0;
        _executingCommand = _sourceValid = _destinationValid = false;
    }

    private V9938VramTimingState CaptureVramTiming() => new(_vramPhase, _vramLine, _cpuDelay, _cpuAddress,
        _cpuOperation, _cpuData, _commandStage, _commandSource, _commandDestination, _frameLines, _cpuAddressAdvanced,
        _nextCpuOperation, _nextCpuDelay, _nextCpuData);

    private void RestoreVramTiming(V9938VramTimingState? state)
    {
        ResetVramTiming();
        if (state is null) return;
        if (state.FrameLines is not (262 or 313) || state.Phase is < 0 or >= 1368 || state.Line < 0
            || state.Line >= state.FrameLines || state.CpuDelay is < -6 or > CpuRegistrationDelay + CpuLookahead
            || state.NextOperation is < 0 or > 2 || state.NextDelay is < -200 or > CpuRegistrationDelay + CpuLookahead
            || state.CpuAddress is < 0 or >= 0x20000 || state.CpuOperation is < 0 or > 2
            || state.CommandStage is < 0 or > 2)
            throw new InvalidDataException("Invalid V9938 VRAM timing state.");
        _vramPhase = state.Phase; _vramLine = state.Line; _cpuDelay = state.CpuDelay;
        _frameLines = state.FrameLines;
        _cpuAddress = state.CpuAddress; _cpuOperation = state.CpuOperation; _cpuData = state.CpuData;
        _cpuAddressAdvanced = state.AddressAdvanced;
        _nextCpuOperation = state.NextOperation; _nextCpuDelay = state.NextDelay; _nextCpuData = state.NextData;
        _commandStage = state.CommandStage;
        _commandSource = state.CommandSource; _commandDestination = state.CommandDestination;
        _sourceValid = _commandStage > 0 && _code is 9 or 13 or 14;
        _destinationValid = (_commandStage > 0 && _code is 5 or 7 or 8 or 11) || (_commandStage > 1 && _code == 9);
    }

    // The command counter pauses during stretched memory cycles in horizontal blanking.
    // https://github.com/openMSX/openMSX/blob/master/src/video/VDPAccessSlots.cc
    private int CommandClockAdvance(int start, int advance)
    {
        int end = start + advance;
        if (end <= 1328) return advance;
        // Character and text grids have no stretched memory cycles.
        // https://github.com/openMSX/openMSX/blob/master/src/video/VDPAccessSlots.cc
        if (Mode is not (12 or 16 or 20 or 28)) return advance;
        static int Padding(int from, int to, int at, int length) =>
            Math.Max(0, Math.Min(to, at) - Math.Max(from, at - length));
        bool display = DisplaySlotsActive;
        bool sprites = display && (_reg[8] & 2) == 0;
        return advance - (sprites
            ? Padding(start, end, 1330, 2) + Padding(start, end, 1337, 1) + Padding(start, end, 1348, 1)
            : display
                ? Padding(start, end, 1332, 2) + Padding(start, end, 1342, 2)
                : Padding(start, end, 1334, 2) + Padding(start, end, 1344, 2));
    }

    // perf-reviewed 2026-12-18: cache the grid per line segment, Release 100k writes, best of 5: 13.93 -> 11.80 ms, 0 B.
    // Request delay and buffering: 34.75 -> 26.14 ms after skipping ineligible slots, 0 B.
    // perf-reviewed 2026-12-18: tight-slot timing, Release best of 5: 100k writes 33.31 -> 29.37 ms,
    // 1000 LMMM 8x8 commands 52.90 -> 52.59 ms, 0 B; differences within run noise.
    // Each CPU T-state is six VDP master clocks. CPU requests win a shared slot.
    private void AdvanceVram(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        while (cycles > 0)
        {
            long clocks = Math.Min(cycles, 1_000_000) * 6;
            cycles -= clocks / 6;
            int[]? slots = null;
            int boundary = 0;
            while (clocks > 0)
            {
                if (_cpuOperation == 0 && (_code == 0 || _ready))
                {
                    long total = _vramPhase + clocks;
                    int remaining = (_frameLines - _vramLine) * 1368;
                    if (total >= remaining)
                    {
                        total -= remaining;
                        _frameLines = RequestedFrameLines;
                        total %= _frameLines * 1368;
                        _vramLine = (int)(total / 1368);
                    }
                    else _vramLine += (int)(total / 1368);
                    _vramPhase = (int)(total % 1368);
                    break;
                }
                if (slots is null)
                {
                    slots = AccessSlots;
                    boundary = _vramPhase < 162 && (_vramLine == ScreenHeight || _vramLine == _frameLines - 1) ? 162 : 1368;
                }
                int index = -1;
                int distance;
                if (_cpuOperation != 0 && _cpuDelay > 0 && (_code == 0 || _ready))
                {
                    // No command can use these slots, and the CPU is still
                    // waiting for its lookahead. Skip directly to eligibility.
                    distance = _cpuDelay;
                }
                else
                {
                    index = Array.BinarySearch(slots, _vramPhase);
                    if (index < 0) index = ~index;
                    distance = index < slots.Length ? slots[index] - _vramPhase : 1368 - _vramPhase;
                }
                distance = Math.Min(distance, boundary - _vramPhase);
                // Slots at the current phase are consumed only when time advances.
                if (distance == 0) distance = 1;
                int advance = (int)Math.Min(clocks, distance);
                bool slot = index >= 0 && index < slots.Length && slots[index] == _vramPhase && advance == 1;
                int delayAtSlot = _cpuDelay;
                int nextDelayAtSlot = _nextCpuDelay;
                if (_cpuOperation != 0) _cpuDelay = Math.Max(-6, _cpuDelay - advance);
                if (_nextCpuOperation != 0) _nextCpuDelay = Math.Max(-200, _nextCpuDelay - advance);
                if (_commandCycles != 0)
                    _commandCycles = Math.Max(0, _commandCycles - CommandClockAdvance(_vramPhase, advance));
                _vramPhase += advance;
                clocks -= advance;
                if (slot)
                {
                    // A CPU cannot use the second half of a six-clock slot pair.
                    bool tight = index > 0 && slots[index] - slots[index - 1] == 6;
                    bool late = IsLateCpuSlot(slots, _vramPhase - advance);
                    if (_cpuOperation != 0 && !tight && delayAtSlot <= (late ? -2 : 0))
                        CompleteCpuVram(late, nextDelayAtSlot, slots == CharacterSlots);
                    // A tight slot in this narrow registration window performs
                    // a dummy read and is unavailable to the command engine.
                    // https://github.com/openMSX/openMSX/blob/master/src/video/VDP.cc
                    else if (!(tight && _cpuOperation != 0 && delayAtSlot is >= -5 and <= -2)
                        && _code != 0 && !_ready && _commandCycles == 0)
                    {
                        AdvanceCommandSlot();
                        // Tight memory cycles finish one clock late for the command engine.
                        // https://github.com/openMSX/openMSX/blob/master/src/video/VDPAccessSlots.cc
                        if (tight && _commandCycles != 0) _commandCycles++;
                    }
                }
                if (_vramPhase == 1368)
                {
                    _vramPhase = 0;
                    if (++_vramLine == _frameLines) { _vramLine = 0; _frameLines = RequestedFrameLines; }
                    slots = null;
                }
                else if (_vramPhase == boundary) slots = null;
            }
        }
    }
}
