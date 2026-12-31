using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Cpu.M68030;

/// <summary>
/// Allocation-free MC68030 PMMU with TT0/TT1 transparent translation, 64-entry ATC (TLB),
/// and multi-level short/long page-table walker.
/// </summary>
public sealed class M68030Pmmu
{
    public const uint TcEnableBit = 0x8000_0000u;
    public const uint TcSreBit = 0x0200_0000u;
    public const uint TcFclBit = 0x0100_0000u;

    public const ushort MmusrBusError = 0x8000;
    public const ushort MmusrLimitViolation = 0x4000;
    public const ushort MmusrSupervisorOnly = 0x2000;
    public const ushort MmusrWriteProtected = 0x0800;
    public const ushort MmusrInvalid = 0x0400;
    public const ushort MmusrModified = 0x0200;
    public const ushort MmusrTransparent = 0x0040;

    private const int AtcSize = 64;

    private struct AtcEntry
    {
        public uint LogicalPage;
        public uint PhysicalPage;
        public byte FunctionCode;
        public bool Valid;
        public bool WriteProtected;
        public bool Modified;
    }

    private readonly AtcEntry[] _atc = new AtcEntry[AtcSize];
    private readonly int[] _ti = new int[4];
    private uint _lastLogicalPage;
    private uint _lastPhysicalPage;
    private uint _lastPageMask;
    private byte _lastFc;
    private bool _lastWriteProtected;
    private bool _lastModified;
    private bool _lastValid;

    public uint Tc { get; set; }
    public ulong Srp { get; set; }
    public ulong Crp { get; set; }
    public uint Tt0 { get; set; }
    public uint Tt1 { get; set; }
    public ushort Mmusr { get; set; }

    public bool Enabled => (Tc & TcEnableBit) != 0;

    public void Reset()
    {
        Tc = 0;
        Srp = 0;
        Crp = 0;
        Tt0 = 0;
        Tt1 = 0;
        Mmusr = 0;
        FlushAll();
    }

    public void FlushAll()
    {
        _lastValid = false;
        for (var i = 0; i < AtcSize; i++)
            _atc[i].Valid = false;
    }

    public void Flush(uint logicalAddress, byte fc, byte fcMask, bool matchAddress)
    {
        _lastValid = false;
        if (!matchAddress && fcMask == 0)
        {
            FlushAll();
            return;
        }

        var pageSizeShift = PageSizeShift;
        var pageMask = ~((1u << pageSizeShift) - 1u);
        var targetPage = logicalAddress & pageMask;
        for (var i = 0; i < AtcSize; i++)
        {
            if (!_atc[i].Valid) continue;
            var fcMatch = ((_atc[i].FunctionCode ^ fc) & fcMask) == 0;
            var addrMatch = !matchAddress || _atc[i].LogicalPage == targetPage;
            if (fcMatch && addrMatch)
                _atc[i].Valid = false;
        }
    }

    private int PageSizeShift => (int)((Tc >> 20) & 0x0Fu);
    private int InitialShift => (int)((Tc >> 16) & 0x0Fu);

    public bool TryTransparentTranslate(uint logicalAddress, M68kFunctionCode fc, bool isWrite, out bool writeProtectFault)
    {
        writeProtectFault = false;
        if (MatchesTt(Tt0, logicalAddress, (byte)fc, isWrite, out var wp0))
        {
            writeProtectFault = wp0;
            return true;
        }
        if (MatchesTt(Tt1, logicalAddress, (byte)fc, isWrite, out var wp1))
        {
            writeProtectFault = wp1;
            return true;
        }
        return false;
    }

    private static bool MatchesTt(uint tt, uint addr, byte fc, bool isWrite, out bool wpFault)
    {
        wpFault = false;
        if ((tt & 0x8000u) == 0) return false; // E bit = 0

        var addrBase = tt & 0xFF00_0000u;
        var addrMask = (tt << 8) & 0xFF00_0000u;
        if (((addr ^ addrBase) & ~addrMask) != 0) return false;

        var fcBase = (byte)((tt >> 4) & 7u);
        var fcMask = (byte)(tt & 7u);
        if (((fc ^ fcBase) & ~fcMask) != 0) return false;

        var readWriteCheck = (tt & 0x0200u) == 0; // RWM = 0 means RW bit is checked
        if (readWriteCheck)
        {
            var allowRead = (tt & 0x0100u) != 0;
            if (allowRead == isWrite) return false;
        }

        wpFault = isWrite && (tt & 0x0004u) != 0; // WP bit
        return true;
    }

    // perf-reviewed 2026-12-31 (M68k30-01): 1-entry ATC fast-path before TT/page-mask/ATC index lookup; invalidated in FlushAll/Flush.
    public uint Translate(uint logicalAddress, M68kFunctionCode fc, bool isWrite, Func<uint, uint> readLong, Action<uint, uint>? writeLong, out bool fault)
    {
        fault = false;
        var fcByte = (byte)fc;
        if (_lastValid && Enabled && ((Tt0 | Tt1) & 0x8000u) == 0
            && (logicalAddress & _lastPageMask) == _lastLogicalPage
            && _lastFc == fcByte)
        {
            if (isWrite && _lastWriteProtected)
            {
                fault = true;
                return 0;
            }
            if (!isWrite || _lastModified)
                return _lastPhysicalPage | (logicalAddress & ~_lastPageMask);
        }
        if (TryTransparentTranslate(logicalAddress, fc, isWrite, out var ttWpFault))
        {
            if (ttWpFault) { fault = true; return 0; }
            return logicalAddress;
        }

        if (!Enabled)
            return logicalAddress;

        var ps = PageSizeShift;
        if (ps < 8 || ps > 15)
        {
            fault = true;
            return 0;
        }

        var pageMask = ~((1u << ps) - 1u);
        var logicalPage = logicalAddress & pageMask;
        var atcIndex = (int)(((logicalPage >> ps) ^ fcByte) & (AtcSize - 1));

        ref var entry = ref _atc[atcIndex];
        if (entry.Valid && entry.LogicalPage == logicalPage && entry.FunctionCode == fcByte)
        {
            if (isWrite && entry.WriteProtected)
            {
                fault = true;
                return 0;
            }
            if (isWrite && !entry.Modified)
                entry.Modified = true;
            _lastLogicalPage = logicalPage;
            _lastPhysicalPage = entry.PhysicalPage;
            _lastPageMask = pageMask;
            _lastFc = fcByte;
            _lastWriteProtected = entry.WriteProtected;
            _lastModified = entry.Modified;
            _lastValid = true;
            return entry.PhysicalPage | (logicalAddress & ~pageMask);
        }

        var physicalPage = WalkTable(logicalAddress, fc, isWrite, readLong, writeLong, out var status, out _);
        Mmusr = status;
        var faultMask = MmusrInvalid | MmusrBusError | MmusrLimitViolation | MmusrSupervisorOnly | (isWrite ? MmusrWriteProtected : (ushort)0);
        if ((status & faultMask) != 0)
        {
            fault = true;
            return 0;
        }

        entry.LogicalPage = logicalPage;
        entry.PhysicalPage = physicalPage & pageMask;
        entry.FunctionCode = fcByte;
        entry.Valid = true;
        entry.WriteProtected = (status & MmusrWriteProtected) != 0 || ((status & MmusrInvalid) == 0 && IsLastWalkWriteProtected);
        entry.Modified = isWrite || (status & MmusrModified) != 0;

        return (physicalPage & pageMask) | (logicalAddress & ~pageMask);
    }

    private bool IsLastWalkWriteProtected { get; set; }

    public ushort Test(uint logicalAddress, M68kFunctionCode fc, bool isWrite, Func<uint, uint> readLong, out uint descriptorAddress)
    {
        if (TryTransparentTranslate(logicalAddress, fc, isWrite, out var ttWpFault))
        {
            descriptorAddress = 0;
            return (ushort)(MmusrTransparent | (ttWpFault ? MmusrWriteProtected : 0));
        }
        if (!Enabled)
        {
            descriptorAddress = 0;
            return MmusrInvalid;
        }
        _ = WalkTable(logicalAddress, fc, isWrite, readLong, null, out var status, out descriptorAddress);
        Mmusr = status;
        return status;
    }

    private uint WalkTable(uint logicalAddress, M68kFunctionCode fc, bool isWrite, Func<uint, uint> readLong, Action<uint, uint>? writeLong, out ushort status, out uint descriptorAddress)
    {
        IsLastWalkWriteProtected = false;
        descriptorAddress = 0;
        status = 0;

        var ps = PageSizeShift;
        if (ps < 8 || ps > 15)
        {
            status = MmusrInvalid;
            return 0;
        }

        var useSrp = (Tc & TcSreBit) != 0 && ((byte)fc & 4) != 0;
        var root = useSrp ? Srp : Crp;
        var rootDt = (int)((root >> 32) & 3UL);
        if (rootDt == 0)
        {
            status = MmusrInvalid;
            return 0;
        }

        var tableAddr = (uint)(root & 0xFFFF_FFF0UL);
        var limit = (uint)((root >> 48) & 0x7FFFUL);
        var lowerLimit = (root & (1UL << 63)) != 0;
        var shift = InitialShift;
        var levelCount = 0;

        _ti[0] = (int)((Tc >> 12) & 0x0Fu);
        _ti[1] = (int)((Tc >> 8) & 0x0Fu);
        _ti[2] = (int)((Tc >> 4) & 0x0Fu);
        _ti[3] = (int)(Tc & 0x0Fu);

        var fclEnabled = (Tc & TcFclBit) != 0;
        var currentDt = rootDt;
        var wpAccum = false;
        var supAccum = false;
        var startLevel = fclEnabled ? -1 : 0;

        for (var level = startLevel; level < 4; level++)
        {
            uint index;
            if (level == -1)
            {
                // MC68030 Function Code Lookup (TC.FCL=1): first level is indexed by 3-bit FC.
                index = (uint)((byte)fc & 7);
                levelCount++;
            }
            else
            {
                var bits = _ti[level];
                if (bits == 0) break;
                levelCount++;

                index = bits >= 32 ? 0u : (logicalAddress << shift) >> (32 - bits);
                shift += bits;
            }

            if (level == startLevel && (rootDt is 2 or 3))
            {
                if ((!lowerLimit && index > limit) || (lowerLimit && index < limit))
                {
                    status = (ushort)(MmusrLimitViolation | MmusrInvalid | levelCount);
                    return 0;
                }
            }

            var isLongDesc = currentDt == 3;
            var descSize = isLongDesc ? 8u : 4u;
            var descAddr = unchecked(tableAddr + index * descSize);
            descriptorAddress = descAddr;

            uint hi, lo;
            if (isLongDesc)
            {
                hi = readLong(descAddr);
                lo = readLong(descAddr + 4);
            }
            else
            {
                hi = 0;
                lo = readLong(descAddr);
            }

            var dt = (int)(isLongDesc ? (hi & 3u) : (lo & 3u));
            var flags = isLongDesc ? hi : lo;
            if (dt == 0)
            {
                status = (ushort)(MmusrInvalid | levelCount);
                return 0;
            }

            if ((flags & 0x04u) != 0) wpAccum = true;
            if (isLongDesc && (hi & 0x0100u) != 0) supAccum = true;

            if (dt == 1) // Page descriptor (or early termination)
            {
                var modified = (flags & 0x10u) != 0;
                if (supAccum && ((byte)fc & 4) == 0)
                {
                    status = (ushort)(MmusrSupervisorOnly | levelCount);
                    return 0;
                }
                if (isWrite && wpAccum)
                {
                    status = (ushort)(MmusrWriteProtected | levelCount);
                    return 0;
                }

                // Update U (bit 3) and M (bit 4) if writer provided
                if (writeLong is not null)
                {
                    var newFlags = flags | 0x08u | (isWrite ? 0x10u : 0u);
                    if (newFlags != flags)
                        writeLong(isLongDesc ? descAddr : descAddr, newFlags);
                }

                IsLastWalkWriteProtected = wpAccum;
                var pageMask = ~((1u << ps) - 1u);
                // Early termination (including FCL level -1) passes untranslated lower logical address bits through.
                uint physPage;
                if (level == -1)
                {
                    physPage = logicalAddress & pageMask;
                }
                else
                {
                    var untranslatedBits = 32 - shift;
                    if (untranslatedBits > ps && untranslatedBits < 32)
                    {
                        var lowMask = (1u << untranslatedBits) - 1u;
                        physPage = ((lo & ~lowMask) | (logicalAddress & lowMask)) & pageMask;
                    }
                    else
                    {
                        physPage = lo & pageMask;
                    }
                }
                status = (ushort)((wpAccum ? MmusrWriteProtected : 0) | (modified || isWrite ? MmusrModified : 0) | (supAccum ? MmusrSupervisorOnly : 0) | levelCount);
                return physPage;
            }

            // Next-level table descriptor (dt == 2 short or dt == 3 long)
            currentDt = dt;
            tableAddr = lo & 0xFFFF_FFF0u;
        }

        status = (ushort)(MmusrInvalid | levelCount);
        return 0;
    }
}
