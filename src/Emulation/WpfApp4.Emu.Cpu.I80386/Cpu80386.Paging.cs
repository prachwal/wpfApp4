using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>80386 two-level 4 KB paging translation and page-fault state.</summary>
// perf-reviewed 2026-12-06: split TLB hit fast paths (TranslateLinearReadPaged/WritePaged with packed Flags and ref readonly)
// from cold page-walk/fault path, plus 1-entry code-page cache in StepSliceCore + TryDecodeFromFirstByte;
// measured Pc486DX2 V86 paged 20M cycles (Release, best of 5): 1143.5 ms (17.49 M cyc/s, 26.5%) -> 762.4 ms (26.23 M cyc/s, 39.7%), 40 B;
// non-paged 32-bit RAM loop: 651.8 ms (46.5%) -> 634.0 ms (47.8%), 40 B.
public sealed partial class Cpu80386
{
    private const byte TlbWritable = 1;
    private const byte TlbUserAccessible = 2;
    private const byte TlbDirty = 4;
    private const byte TlbDirectRam = 8;

    /// <summary>Translates a debugger read without setting page flags or raising a guest fault.</summary>
    public bool TryTranslateDebugLinearAddress(uint linearAddress, out uint physicalAddress)
    {
        physicalAddress = linearAddress;
        if ((State.CR0 & 0x80000000u) == 0) return true;

        uint page = linearAddress >> 12;
        ref readonly var cached = ref _tlb[(int)(page & (TlbEntries - 1))];
        bool user = IsUserPagingMode;
        if (cached.Generation == _tlbGeneration && cached.LinearPage == page
            && (!user || (cached.Flags & TlbUserAccessible) != 0))
        {
            physicalAddress = cached.PhysicalPage | (linearAddress & 0xFFFu);
            return true;
        }

        uint directory = _physicalBus.ReadDword((State.CR3 & 0xFFFFF000u) + ((linearAddress >> 22) * 4u));
        if ((directory & 1u) == 0) return false;
        uint table = _physicalBus.ReadDword((directory & 0xFFFFF000u) + ((page & 0x3FFu) * 4u));
        if ((table & 1u) == 0 || (user && (directory & table & 4u) == 0)) return false;
        physicalAddress = (table & 0xFFFFF000u) | (linearAddress & 0xFFFu);
        return true;
    }

    private bool IsUserPagingMode
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (State.SystemEflags & 0x20000u) != 0 || (!State.ProtectedModeEntryCplZero && (State.SegmentSelectors[1] & 3) == 3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal uint TranslateLinearAddress(uint linearAddress, bool write = false, bool supervisor = false)
    {
        if ((int)State.CR0 >= 0) return linearAddress;
        return write
            ? TranslateLinearWritePaged(linearAddress, supervisor)
            : TranslateLinearReadPaged(linearAddress, supervisor);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint TranslateLinearReadPaged(uint linearAddress, bool supervisor)
    {
        var user = !supervisor && IsUserPagingMode;
        var linearPage = linearAddress >> 12;
        ref readonly var cached = ref _tlb[(int)(linearPage & (TlbEntries - 1))];
        if (cached.Generation == _tlbGeneration && cached.LinearPage == linearPage
            && (!user || (cached.Flags & TlbUserAccessible) != 0))
        {
            return cached.PhysicalPage | (linearAddress & 0xFFFu);
        }
        return TranslateLinearAddressSlow(linearAddress, write: false, user);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint TranslateLinearWritePaged(uint linearAddress, bool supervisor)
    {
        var user = !supervisor && IsUserPagingMode;
        var linearPage = linearAddress >> 12;
        ref readonly var cached = ref _tlb[(int)(linearPage & (TlbEntries - 1))];
        if (cached.Generation == _tlbGeneration && cached.LinearPage == linearPage)
        {
            var required = user
                ? (byte)(TlbUserAccessible | TlbWritable | TlbDirty)
                : (_is486 && (State.CR0 & 0x10000u) != 0 ? (byte)(TlbWritable | TlbDirty) : TlbDirty);
            if ((cached.Flags & required) == required)
                return cached.PhysicalPage | (linearAddress & 0xFFFu);
        }
        return TranslateLinearAddressSlow(linearAddress, write: true, user);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private uint TranslateLinearAddressSlow(uint linearAddress, bool write, bool user)
    {
        var writeProtect = _is486 && !user && write && (State.CR0 & 0x10000u) != 0;
        var linearPage = linearAddress >> 12;
        var slot = (int)(linearPage & (TlbEntries - 1));
        ref var cached = ref _tlb[slot];
        if (cached.Generation == _tlbGeneration && cached.LinearPage == linearPage)
        {
            var flags = cached.Flags;
            if ((user && (flags & TlbUserAccessible) == 0)
                || (write && (user || writeProtect) && (flags & TlbWritable) == 0))
            {
                throw PageFault(linearAddress, present: true, write, user);
            }
            if (write && (flags & TlbDirty) == 0)
            {
                var pteAddress = _tlbPteAddress[slot];
                _physicalBus.WriteDword(pteAddress, _physicalBus.ReadDword(pteAddress) | 0x40u);
                cached = cached with { Flags = (byte)(flags | TlbDirty) };
            }
            return cached.PhysicalPage | (linearAddress & 0xFFFu);
        }

        var directoryAddress = (State.CR3 & 0xFFFFF000u) + ((linearAddress >> 22) * 4u);
        var directoryEntry = _physicalBus.ReadDword(directoryAddress);
        if ((directoryEntry & 1u) == 0)
            throw PageFault(linearAddress, present: false, write, user);

        if ((directoryEntry & 0x20u) == 0)
        {
            directoryEntry |= 0x20u;
            _physicalBus.WriteDword(directoryAddress, directoryEntry);
        }
        var tableAddress = (directoryEntry & 0xFFFFF000u) + (((linearAddress >> 12) & 0x3FFu) * 4u);
        var tableEntry = _physicalBus.ReadDword(tableAddress);
        if ((tableEntry & 1u) == 0)
            throw PageFault(linearAddress, present: false, write, user);

        var writable = (directoryEntry & tableEntry & 2u) != 0;
        var userAccessible = (directoryEntry & tableEntry & 4u) != 0;
        if ((user && !userAccessible) || (write && (user || writeProtect) && !writable))
        {
            if ((tableEntry & 0x20u) == 0)
            {
                tableEntry |= 0x20u;
                _physicalBus.WriteDword(tableAddress, tableEntry);
            }
            throw PageFault(linearAddress, present: true, write, user);
        }

        var neededBits = write ? 0x60u : 0x20u;
        if ((tableEntry & neededBits) != neededBits)
        {
            tableEntry |= neededBits;
            _physicalBus.WriteDword(tableAddress, tableEntry);
        }
        var physicalPage = tableEntry & 0xFFFFF000u;
        var newFlags = (byte)((writable ? TlbWritable : 0)
            | (userAccessible ? TlbUserAccessible : 0)
            | (write || (tableEntry & 0x40u) != 0 ? TlbDirty : 0)
            | (IsDirectRam(physicalPage, 4096) ? TlbDirectRam : 0));
        _tlbPteAddress[slot] = tableAddress;
        cached = new(_tlbGeneration, linearPage, physicalPage, newFlags);
        return physicalPage | (linearAddress & 0xFFFu);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private uint ResolvePagedCodePage(uint linearStart, uint linearPage, bool user)
    {
        var physPage = TranslateLinearReadPaged(linearStart, supervisor: false) & 0xFFFFF000u;
        _codeTlbGeneration = _tlbGeneration;
        _codeTlbLinearPage = linearPage;
        _codeTlbPhysicalPage = physPage;
        _codeTlbUser = user;
        return physPage;
    }

    private Cpu80386FaultException PageFault(uint linearAddress, bool present, bool write, bool user)
    {
        State.CR2 = linearAddress;
        var errorCode = (ushort)((present ? 1 : 0) | (write ? 2 : 0) | (user ? 4 : 0));
        return new Cpu80386FaultException(14, "Brak dostępu do strony 80386.", errorCode);
    }
}
