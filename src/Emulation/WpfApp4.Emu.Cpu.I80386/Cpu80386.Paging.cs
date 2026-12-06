namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>80386 two-level 4 KB paging translation and page-fault state.</summary>
public sealed partial class Cpu80386
{
    internal uint TranslateLinearAddress(uint linearAddress, bool write = false, bool supervisor = false)
    {
        if ((int)State.CR0 >= 0) return linearAddress;

        var user = !supervisor && (CurrentPrivilegeLevel == 3 || (State.RawEflags & 0x20000) != 0);
        var writeProtect = _is486 && !user && write && (State.CR0 & 0x10000u) != 0;
        var linearPage = linearAddress >> 12;
        var slot = (int)(linearPage & (TlbEntries - 1));
        var cached = _tlb[slot];
        if (cached.Generation == _tlbGeneration && cached.LinearPage == linearPage)
        {
            if (user && !cached.UserAccessible || write && (user || writeProtect) && !cached.Writable)
                throw PageFault(linearAddress, present: true, write, user);
            if (write && !cached.Dirty)
            {
                _physicalBus.WriteDword(cached.PteAddress, _physicalBus.ReadDword(cached.PteAddress) | 0x40);
                _tlb[slot] = cached with { Dirty = true };
            }
            return cached.PhysicalPage | (linearAddress & 0xFFF);
        }

        var directoryAddress = (State.CR3 & 0xFFFFF000) + ((linearAddress >> 22) * 4);
        var directoryEntry = _physicalBus.ReadDword(directoryAddress);
        if ((directoryEntry & 1) == 0)
            throw PageFault(linearAddress, present: false, write, user);

        if ((directoryEntry & 0x20) == 0)
        {
            directoryEntry |= 0x20;
            _physicalBus.WriteDword(directoryAddress, directoryEntry);
        }
        var tableAddress = (directoryEntry & 0xFFFFF000) + (((linearAddress >> 12) & 0x3FF) * 4);
        var tableEntry = _physicalBus.ReadDword(tableAddress);
        if ((tableEntry & 1) == 0)
            throw PageFault(linearAddress, present: false, write, user);

        var writable = (directoryEntry & tableEntry & 2) != 0;
        var userAccessible = (directoryEntry & tableEntry & 4) != 0;
        if (user && !userAccessible || write && (user || writeProtect) && !writable)
        {
            if ((tableEntry & 0x20) == 0)
            {
                tableEntry |= 0x20;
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
        _tlb[slot] = new(_tlbGeneration, linearPage, tableEntry & 0xFFFFF000, tableAddress,
            writable, userAccessible, write || (tableEntry & 0x40) != 0);
        return (tableEntry & 0xFFFFF000) | (linearAddress & 0xFFF);
    }

    private Cpu80386FaultException PageFault(uint linearAddress, bool present, bool write, bool user)
    {
        State.CR2 = linearAddress;
        var errorCode = (ushort)((present ? 1 : 0) | (write ? 2 : 0) | (user ? 4 : 0));
        return new Cpu80386FaultException(14, "Brak dostępu do strony 80386.", errorCode);
    }

    private uint ReadPhysicalDword(uint address) => _physicalBus.ReadDword(address);
}
