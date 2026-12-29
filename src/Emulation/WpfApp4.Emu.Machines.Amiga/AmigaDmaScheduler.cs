using System.Numerics;
using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Machines.Amiga;

public enum AmigaDmaSlotOwner : byte
{
    Free = 0,
    Refresh = 1,
    Disk = 2,
    Audio = 3,
    Sprite = 4,
    Bitplane = 5,
    Copper = 6
}

/// <summary>
/// Explicit 227-colour-clock OCS Agnus DMA slot arbiter (HRM Chapter 6):
/// Refresh (4) -> Disk (3) -> Audio (4) -> Sprites (16) -> Bitplanes -> Copper -> Blitter / CPU.
/// </summary>
internal sealed class AmigaDmaScheduler
{
    public const int SlotsPerLine = AmigaCopper.LineClocks; // 227 (0x00..0xE2)
    public const int RefreshSlotCount = 4;
    public const int MaxDiskSlots = 3;
    public const int MaxAudioSlots = 4;
    public const int MaxSpriteSlots = 16;

    private readonly byte[] _slots = new byte[SlotsPerLine];
    private readonly byte[] _prefixPriority1 = new byte[SlotsPerLine + 1];
    private readonly byte[] _prefixPriority0 = new byte[SlotsPerLine + 1];

    private bool _hasCachedSchedule;
    private int _firstContestedEvenSlot = SlotsPerLine;
    private int _lastContestedEvenSlot = -1;
    private int _cachedDiskSlots;
    private byte _cachedAudioMask;
    private int _cachedSpriteSlots;
    private int _cachedBitplaneSlots;
    private int _cachedCopperSlots;
    private int _cachedDdfStart;
    private int _cachedFetchWordsLores;

    public int RefreshDmaSlots { get; private set; }
    public int DiskDmaSlots { get; private set; }
    public int AudioDmaSlots { get; private set; }
    public int SpriteDmaSlots { get; private set; }
    public int BitplaneDmaSlots { get; private set; }
    public int CopperDmaSlots { get; private set; }
    public int NonBlitterDmaSlots { get; private set; }
    public int ContestedEvenSlots { get; private set; }
    public int FreeSlots { get; private set; }
    public int MaxBlitterSlotsPriority0 { get; private set; }
    public bool HasEvenSlotContention { get; private set; }

    public AmigaDmaScheduler() => Reset();

    public void Reset()
    {
        _hasCachedSchedule = false;
        UpdateSchedule(dmacon: 0, floppyDmaActive: false, spriteSlots: 0, bitplaneSlots: 0, copperSlots: 0, ddfStart: 0x38, fetchWordsLores: 20);
    }

    public AmigaDmaSlotOwner GetSlotOwner(int slot) => (uint)slot < SlotsPerLine ? (AmigaDmaSlotOwner)_slots[slot] : AmigaDmaSlotOwner.Free;

    // perf-reviewed 2026-12-27: 0 B allocation; caches the base 227-slot schedule across identical scanlines.
    public void UpdateSchedule(ushort dmacon, bool floppyDmaActive, int spriteSlots, int bitplaneSlots, int copperSlots, int ddfStart, int fetchWordsLores, byte activeAudioMask = 0x0F)
    {
        int diskTarget = (dmacon & 0x0210) == 0x0210 && floppyDmaActive ? MaxDiskSlots : 0;
        byte audioMask = (dmacon & 0x0200) != 0 ? (byte)((dmacon & 0x000F) & activeAudioMask) : (byte)0;
        int spriteTarget = (dmacon & 0x0220) == 0x0220 ? Math.Clamp(spriteSlots, 0, MaxSpriteSlots) : 0;
        int bitplaneTarget = (dmacon & 0x0300) == 0x0300 ? Math.Max(0, bitplaneSlots) : 0;
        int copperTarget = (dmacon & 0x0280) == 0x0280 ? Math.Max(0, copperSlots) : 0;

        if (_hasCachedSchedule
            && _cachedDiskSlots == diskTarget
            && _cachedAudioMask == audioMask
            && _cachedSpriteSlots == spriteTarget
            && _cachedBitplaneSlots == bitplaneTarget
            && _cachedCopperSlots == copperTarget
            && _cachedDdfStart == ddfStart
            && _cachedFetchWordsLores == fetchWordsLores)
        {
            return;
        }

        _hasCachedSchedule = true;
        _cachedDiskSlots = diskTarget;
        _cachedAudioMask = audioMask;
        _cachedSpriteSlots = spriteTarget;
        _cachedBitplaneSlots = bitplaneTarget;
        _cachedCopperSlots = copperTarget;
        _cachedDdfStart = ddfStart;
        _cachedFetchWordsLores = fetchWordsLores;

        Array.Clear(_slots);

        // 1. Refresh: 4 fixed odd slots ($01, $03, $05, $07) — always reserved.
        _slots[0x01] = (byte)AmigaDmaSlotOwner.Refresh;
        _slots[0x03] = (byte)AmigaDmaSlotOwner.Refresh;
        _slots[0x05] = (byte)AmigaDmaSlotOwner.Refresh;
        _slots[0x07] = (byte)AmigaDmaSlotOwner.Refresh;
        RefreshDmaSlots = RefreshSlotCount;

        // 2. Disk: 3 fixed odd slots ($09, $0B, $0D).
        if (diskTarget > 0)
        {
            _slots[0x09] = (byte)AmigaDmaSlotOwner.Disk;
            _slots[0x0B] = (byte)AmigaDmaSlotOwner.Disk;
            _slots[0x0D] = (byte)AmigaDmaSlotOwner.Disk;
        }
        DiskDmaSlots = diskTarget;

        // 3. Audio: up to 4 odd slots ($0F, $11, $13, $15) — one per enabled channel AUD0..AUD3.
        int audioAssigned = 0;
        for (int ch = 0; ch < MaxAudioSlots; ch++)
        {
            if (((audioMask >> ch) & 1) != 0)
            {
                _slots[0x0F + (ch << 1)] = (byte)AmigaDmaSlotOwner.Audio;
                audioAssigned++;
            }
        }
        AudioDmaSlots = audioAssigned;

        // 4. Sprites: up to 16 odd slots ($17..$35, 2 slots per active sprite 0..7).
        for (int i = 0; i < spriteTarget; i++)
            _slots[0x17 + (i << 1)] = (byte)AmigaDmaSlotOwner.Sprite;
        SpriteDmaSlots = spriteTarget;

        // 5. Bitplanes: across the fetch window (DDFSTRT..DDFSTOP), preferring odd slots per 8-clock block first.
        BitplaneDmaSlots = AssignBitplaneSlots(bitplaneTarget, ddfStart, fetchWordsLores);

        // 6. Copper: even slots consumed by Copper ($00, $02, ..., $E2).
        int copperAssigned = 0;
        if (copperTarget > 0)
        {
            for (int h = 0; h < SlotsPerLine && copperAssigned < copperTarget; h += 2)
            {
                if (_slots[h] == (byte)AmigaDmaSlotOwner.Free)
                {
                    _slots[h] = (byte)AmigaDmaSlotOwner.Copper;
                    copperAssigned++;
                }
            }
        }
        CopperDmaSlots = copperAssigned;

        // 7. Build prefix sums of Blitter-eligible free slots for O(1) cycle accounting.
        // BLTPRI=1: all free slots. BLTPRI=0: Blitter yields 1 out of every 4 free slots to CPU.
        int free = 0;
        int contestedEven = 0;
        bool hasEvenContention = false;
        int firstContestedEvenSlot = SlotsPerLine;
        int lastContestedEvenSlot = -1;
        _prefixPriority1[0] = 0;
        _prefixPriority0[0] = 0;
        for (int h = 0; h < SlotsPerLine; h++)
        {
            bool isFree = _slots[h] == (byte)AmigaDmaSlotOwner.Free;
            if ((h & 1) == 0 && !isFree)
            {
                hasEvenContention = true;
                contestedEven++;
                if (h < firstContestedEvenSlot) firstContestedEvenSlot = h;
                lastContestedEvenSlot = h;
            }
            bool allowP0 = isFree && (free & 3) != 3;
            _prefixPriority1[h + 1] = (byte)(_prefixPriority1[h] + (isFree ? 1 : 0));
            _prefixPriority0[h + 1] = (byte)(_prefixPriority0[h] + (allowP0 ? 1 : 0));
            if (isFree) free++;
        }
        HasEvenSlotContention = hasEvenContention;
        ContestedEvenSlots = contestedEven;
        _firstContestedEvenSlot = firstContestedEvenSlot;
        _lastContestedEvenSlot = lastContestedEvenSlot;
        FreeSlots = free;
        MaxBlitterSlotsPriority0 = free - (free >> 2);
        NonBlitterDmaSlots = SlotsPerLine - free;
    }

    private int AssignBitplaneSlots(int target, int ddfStart, int fetchWordsLores)
    {
        if (target <= 0) return 0;

        int assigned = 0;
        int winStart = Math.Clamp(ddfStart, 0, SlotsPerLine);
        int winEnd = Math.Clamp(ddfStart + fetchWordsLores * 8, winStart, SlotsPerLine);

        // Distribute evenly across 8-clock fetch blocks, taking odd slots first so 1..4 LoRes planes leave even slots free.
        for (int blockStart = winStart; blockStart < winEnd && assigned < target; blockStart += 8)
        {
            int blockEnd = Math.Min(winEnd, blockStart + 8);
            int remainingBlocks = (winEnd - blockStart + 7) >> 3;
            int remainingTarget = target - assigned;
            int blockBudget = Math.Min(blockEnd - blockStart, (remainingTarget + remainingBlocks - 1) / remainingBlocks);
            int blockAssigned = 0;

            for (int h = blockStart + 1; h < blockEnd && blockAssigned < blockBudget; h += 2)
            {
                if (_slots[h] == (byte)AmigaDmaSlotOwner.Free)
                {
                    _slots[h] = (byte)AmigaDmaSlotOwner.Bitplane;
                    blockAssigned++;
                    assigned++;
                }
            }
            for (int h = blockStart; h < blockEnd && blockAssigned < blockBudget; h += 2)
            {
                if (_slots[h] == (byte)AmigaDmaSlotOwner.Free)
                {
                    _slots[h] = (byte)AmigaDmaSlotOwner.Bitplane;
                    blockAssigned++;
                    assigned++;
                }
            }
        }

        // Fallback if sprites or window boundary overlapped inside DDFSTRT..DDFSTOP.
        for (int h = winStart; h < winEnd && assigned < target; h++)
        {
            if (_slots[h] == (byte)AmigaDmaSlotOwner.Free)
            {
                _slots[h] = (byte)AmigaDmaSlotOwner.Bitplane;
                assigned++;
            }
        }
        for (int h = 0; h < SlotsPerLine && assigned < target; h++)
        {
            if (_slots[h] == (byte)AmigaDmaSlotOwner.Free)
            {
                _slots[h] = (byte)AmigaDmaSlotOwner.Bitplane;
                assigned++;
            }
        }
        return assigned;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int CountAvailableBlitterCycles(int startTick, int endTick, bool blitterPriority)
    {
        if (endTick <= startTick) return 0;
        byte[] prefix = blitterPriority ? _prefixPriority1 : _prefixPriority0;
        return CyclesBefore(endTick, prefix) - CyclesBefore(startTick, prefix);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int CyclesBefore(int tick, byte[] prefix)
    {
        int slot = tick >> 1;
        int cycles = prefix[slot] << 1;
        if ((tick & 1) != 0 && prefix[slot + 1] > prefix[slot]) cycles++;
        return cycles;
    }

    // Aligns CPU Chip-bus accesses to free colour-clock slots.
    // OCS/ECS 68000 is phase-locked to even slots (4 Chip cycles per contested even slot).
    // AGA Alice/Budgie decouples the 68EC020 so it can use any free odd or even slot (2 Chip cycles per slot).
    public int CalculateCpuChipBusStallCycles(int startLineCycle, long cpuCycles, int accessCount, bool blitterActive, bool blitterPriority, long blitterRemainingCycles, bool blitterHalfBandwidth = false, bool anyFreeSlot = false)
    {
        if (anyFreeSlot)
            return CalculateAgaCpuChipBusStallCycles(startLineCycle, cpuCycles, accessCount, blitterActive, blitterPriority, blitterRemainingCycles, blitterHalfBandwidth);

        if (accessCount <= 0 || (!HasEvenSlotContention && !blitterActive)) return 0;

        int slot = ((startLineCycle + 1) >> 1) & ~1;
        if (slot >= SlotsPerLine) slot = 0;

        const int maxWaitSlots = SlotsPerLine / 2;
        int strideEvenSlots = (int)Math.Clamp(cpuCycles / (4L * accessCount), 1L, maxWaitSlots - 1L);

        if (!blitterActive)
        {
            long lastSlot = slot + (long)(accessCount - 1) * strideEvenSlots * 2;
            if ((slot > _lastContestedEvenSlot && lastSlot < SlotsPerLine) || lastSlot < _firstContestedEvenSlot)
                return 0;
        }

        long blitterSlotsLeft = blitterActive ? Math.Max(1, (blitterRemainingCycles + 1) >> 1) : 0;
        if (blitterActive && blitterPriority && !blitterHalfBandwidth && blitterSlotsLeft >= maxWaitSlots)
            return maxWaitSlots << 2;
        byte[] blitterPrefix = blitterPriority ? _prefixPriority1 : _prefixPriority0;
        int waitedEvenSlots = 0;

        for (int access = 0; access < accessCount; access++)
        {
            int consecutiveBlitterWaits = 0;
            while (waitedEvenSlots < maxWaitSlots)
            {
                bool slotBusy = _slots[slot] != (byte)AmigaDmaSlotOwner.Free;
                if (!slotBusy && blitterSlotsLeft > 0)
                {
                    bool blitterTakesEven = blitterHalfBandwidth
                        ? ((slot >> 1) & 1) == 0 && (blitterPriority || consecutiveBlitterWaits < 3)
                        : (blitterPriority || consecutiveBlitterWaits < 3);
                    if (blitterTakesEven)
                    {
                        slotBusy = true;
                        blitterSlotsLeft--;
                        consecutiveBlitterWaits++;
                    }
                }

                if (!slotBusy)
                {
                    if (access + 1 < accessCount)
                    {
                        int nextSlot = (slot + strideEvenSlots * 2) % (SlotsPerLine + 1);
                        if (blitterSlotsLeft > 0)
                        {
                            int stepSlot = slot + 1;
                            if (stepSlot >= SlotsPerLine) stepSlot = 0;
                            while (stepSlot != nextSlot && blitterSlotsLeft > 0)
                            {
                                if (blitterPrefix[stepSlot + 1] > blitterPrefix[stepSlot])
                                    blitterSlotsLeft--;
                                stepSlot++;
                                if (stepSlot >= SlotsPerLine) stepSlot = 0;
                            }
                        }
                        slot = nextSlot;
                    }
                    break;
                }

                int oddSlot = slot + 1;
                if (oddSlot < SlotsPerLine && blitterSlotsLeft > 0 && blitterPrefix[oddSlot + 1] > blitterPrefix[oddSlot])
                    blitterSlotsLeft--;

                slot += 2;
                if (slot >= SlotsPerLine) slot = 0;
                waitedEvenSlots++;
            }
        }

        return waitedEvenSlots << 2;
    }

    private int CalculateAgaCpuChipBusStallCycles(int startLineCycle, long cpuCycles, int accessCount, bool blitterActive, bool blitterPriority, long blitterRemainingCycles, bool blitterHalfBandwidth)
    {
        if (accessCount <= 0 || (!HasEvenSlotContention && !blitterActive)) return 0;

        int slot = (startLineCycle + 1) >> 1;
        if (slot >= SlotsPerLine) slot = 0;

        const int maxWaitSlots = SlotsPerLine;
        int strideSlots = (int)Math.Clamp(cpuCycles / (2L * accessCount), 1L, maxWaitSlots - 1L);
        long blitterSlotsLeft = blitterActive ? Math.Max(1, (blitterRemainingCycles + 1) >> 1) : 0;
        if (blitterActive && blitterPriority && !blitterHalfBandwidth && blitterSlotsLeft >= maxWaitSlots)
            return maxWaitSlots << 1;
        byte[] blitterPrefix = blitterPriority ? _prefixPriority1 : _prefixPriority0;
        int waitedSlots = 0;
        int consecutiveBlitterWaits = 0;

        for (int access = 0; access < accessCount; access++)
        {
            while (waitedSlots < maxWaitSlots)
            {
                bool slotBusy = _slots[slot] != (byte)AmigaDmaSlotOwner.Free;
                if (!slotBusy && blitterSlotsLeft > 0)
                {
                    bool blitterTakesSlot = blitterHalfBandwidth
                        ? (slot & 1) == 0 && (blitterPriority || consecutiveBlitterWaits < 3)
                        : (blitterPriority || consecutiveBlitterWaits < 3);
                    if (blitterTakesSlot)
                    {
                        slotBusy = true;
                        blitterSlotsLeft--;
                        consecutiveBlitterWaits++;
                    }
                    else
                    {
                        consecutiveBlitterWaits = 0;
                    }
                }
                else
                {
                    consecutiveBlitterWaits = 0;
                }

                if (!slotBusy)
                {
                    if (access + 1 < accessCount)
                    {
                        int nextSlot = (slot + strideSlots) % SlotsPerLine;
                        if (blitterSlotsLeft > 0)
                        {
                            int stepSlot = slot + 1;
                            if (stepSlot >= SlotsPerLine) stepSlot = 0;
                            while (stepSlot != nextSlot && blitterSlotsLeft > 0)
                            {
                                if (blitterPrefix[stepSlot + 1] > blitterPrefix[stepSlot])
                                {
                                    blitterSlotsLeft--;
                                    consecutiveBlitterWaits++;
                                }
                                else
                                {
                                    consecutiveBlitterWaits = 0;
                                }
                                stepSlot++;
                                if (stepSlot >= SlotsPerLine) stepSlot = 0;
                            }
                        }
                        slot = nextSlot;
                    }
                    break;
                }

                slot++;
                if (slot >= SlotsPerLine) slot = 0;
                waitedSlots++;
            }
        }

        return waitedSlots << 1;
    }
}
