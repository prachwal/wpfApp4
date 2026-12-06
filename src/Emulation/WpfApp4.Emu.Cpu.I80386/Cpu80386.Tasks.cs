namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>80386 32-bit TSS task switching and privilege bitmap checks.</summary>
public sealed partial class Cpu80386
{
    private void SwitchTask(ushort selector, bool nested, bool returning, uint savedEip)
    {
        var error = SelectorErrorCode(selector);
        if ((selector & 4) != 0 || !TryReadDescriptor(selector, out var target, out var type, out var targetAddress)
            || (target.AccessRights & 0x10) != 0 || type is not (9 or 11))
            throw new Cpu80386FaultException(13, "Nieprawidłowy selektor TSS.", error);
        if (returning ? type != 11 : type != 9)
            throw new Cpu80386FaultException(13, "Stan busy TSS nie odpowiada rodzajowi przełączenia.", error);
        if ((target.AccessRights & 0x80) == 0) throw new Cpu80386FaultException(11, "TSS nie jest obecny.", error);
        if (target.Limit < 0x67) throw new Cpu80386FaultException(10, "TSS 386 jest krótszy niż minimalny rozmiar.", error);
        if (!State.TrCache.Valid || State.TrCache.Limit < 0x67)
            throw new Cpu80386FaultException(10, "Bieżący TR nie wskazuje kompletnego TSS 386.", SelectorErrorCode(State.TrSelector));
        if ((selector & 0xFFF8) == (State.TrSelector & 0xFFF8))
            throw new Cpu80386FaultException(10, "Nie można przełączyć zadania na bieżący TSS.", error);

        var nextCr3 = LinearBus.ReadDword(target.Base + 28);
        var nextEip = LinearBus.ReadDword(target.Base + 32);
        var nextFlags = LinearBus.ReadDword(target.Base + 36);
        Span<uint> nextGpr = stackalloc uint[8];
        nextGpr[0] = LinearBus.ReadDword(target.Base + 40); nextGpr[1] = LinearBus.ReadDword(target.Base + 44);
        nextGpr[2] = LinearBus.ReadDword(target.Base + 48); nextGpr[3] = LinearBus.ReadDword(target.Base + 52);
        nextGpr[4] = LinearBus.ReadDword(target.Base + 56); nextGpr[5] = LinearBus.ReadDword(target.Base + 60);
        nextGpr[6] = LinearBus.ReadDword(target.Base + 64); nextGpr[7] = LinearBus.ReadDword(target.Base + 68);
        var nextEs = LinearBus.ReadWord(target.Base + 72); var nextCs = LinearBus.ReadWord(target.Base + 76);
        var nextSs = LinearBus.ReadWord(target.Base + 80); var nextDs = LinearBus.ReadWord(target.Base + 84);
        var nextFs = LinearBus.ReadWord(target.Base + 88); var nextGs = LinearBus.ReadWord(target.Base + 92);
        var nextLdtr = LinearBus.ReadWord(target.Base + 96);
        var nextIoMap = LinearBus.ReadWord(target.Base + 102);
        if ((nextCr3 & (_is486 ? 0xFE7u : 0xFFFu)) != 0) throw new Cpu80386FaultException(10, "TSS zawiera nieprawidłowe CR3.", error);
        var newCpl = (byte)(nextCs & 3);

        var old = State.TrCache;
        if (!returning)
        {
            LinearBus.WriteDword(old.Base + 28, State.CR3); LinearBus.WriteDword(old.Base + 32, savedEip); LinearBus.WriteDword(old.Base + 36, State.EFLAGS);
            LinearBus.WriteDword(old.Base + 40, State.EAX); LinearBus.WriteDword(old.Base + 44, State.ECX); LinearBus.WriteDword(old.Base + 48, State.EDX); LinearBus.WriteDword(old.Base + 52, State.EBX);
            LinearBus.WriteDword(old.Base + 56, State.ESP); LinearBus.WriteDword(old.Base + 60, State.EBP); LinearBus.WriteDword(old.Base + 64, State.ESI); LinearBus.WriteDword(old.Base + 68, State.EDI);
            LinearBus.WriteWord(old.Base + 72, State.ES); LinearBus.WriteWord(old.Base + 76, State.CS); LinearBus.WriteWord(old.Base + 80, State.SS);
            LinearBus.WriteWord(old.Base + 84, State.DS); LinearBus.WriteWord(old.Base + 88, State.FS); LinearBus.WriteWord(old.Base + 92, State.GS); LinearBus.WriteWord(old.Base + 96, State.LdtrSelector);
        }
        if (nested) LinearBus.WriteWord(target.Base, State.TrSelector);
        if (!nested) LinearBus.Write(DescriptorAddress(State.TrSelector) + 5, (byte)(old.AccessRights & ~2));
        var busyAccess = (byte)(target.AccessRights | 2);
        LinearBus.Write(targetAddress + 5, busyAccess);

        State.CR3 = nextCr3; FlushTlb(); State.EIP = nextEip; State.EFLAGS = nested ? nextFlags | 0x4000u : nextFlags;
        State.EAX = nextGpr[0]; State.ECX = nextGpr[1]; State.EDX = nextGpr[2]; State.EBX = nextGpr[3];
        State.ESP = nextGpr[4]; State.EBP = nextGpr[5]; State.ESI = nextGpr[6]; State.EDI = nextGpr[7];
        State.TrSelector = selector; State.TrCache = target with { AccessRights = busyAccess };
        State.IoMapBase = nextIoMap; State.CR0 |= 8;
        State.CS = nextCs; State.SS = nextSs; State.ES = nextEs; State.DS = nextDs; State.FS = nextFs; State.GS = nextGs;
        State.ProtectedModeEntryCplZero = false;
        State.LdtrSelector = nextLdtr; State.LdtrCache = default;
        if ((nextLdtr & 0xFFFC) != 0)
        {
            if ((nextLdtr & 4) != 0 || !TryReadDescriptor(nextLdtr, out var ldt, out var ldtType, out _)
                || (ldt.AccessRights & 0x10) != 0 || ldtType != 2)
                throw new Cpu80386FaultException(10, "TSS wskazuje nieprawidłowy LDTR.", error);
            if ((ldt.AccessRights & 0x80) == 0) throw new Cpu80386FaultException(10, "LDT zadania nie jest obecna.", error);
            State.LdtrCache = ldt;
        }

        if ((nextFlags & 0x20000) != 0)
        {
            static Cpu80386SegmentCache RealCache(ushort value, bool code) =>
                new(value, (uint)value << 4, 0xFFFF, code ? (byte)0x9B : (byte)0x93, false, false, true);
            State.CsCache = RealCache(nextCs, true);
            State.SsCache = RealCache(nextSs, false);
            State.EsCache = RealCache(nextEs, false);
            State.DsCache = RealCache(nextDs, false);
            State.FsCache = RealCache(nextFs, false);
            State.GsCache = RealCache(nextGs, false);
        }
        else
        {
        if (!TryReadDescriptor(nextCs, out var code, out var codeType, out var codeAddress)
            || (code.AccessRights & 0x18) != 0x18 || (codeType & 8) == 0)
            throw new Cpu80386FaultException(10, "TSS zawiera nieprawidłowy CS.", SelectorErrorCode(nextCs));
        var codeDpl = (byte)((code.AccessRights >> 5) & 3);
        if (((codeType & 4) == 0 && codeDpl != newCpl) || ((codeType & 4) != 0 && codeDpl > newCpl))
            throw new Cpu80386FaultException(10, "CS zadania narusza DPL/CPL.", SelectorErrorCode(nextCs));
        if ((code.AccessRights & 0x80) == 0) throw new Cpu80386FaultException(11, "CS zadania nie jest obecny.", SelectorErrorCode(nextCs));
        if (nextEip > code.Limit) throw new Cpu80386FaultException(10, "EIP zadania przekracza limit CS.");
        State.CsCache = code;

        if (!TryReadDescriptor(nextSs, out var stack, out var stackType, out var stackAddress)
            || (stack.AccessRights & 0x1A) != 0x12)
            throw new Cpu80386FaultException(13, "TSS zawiera nieprawidłowy SS.", SelectorErrorCode(nextSs));
        if ((stack.AccessRights & 0x80) == 0) throw new Cpu80386FaultException(12, "SS zadania nie jest obecny.", SelectorErrorCode(nextSs));
        if ((stackType & 8) != 0) throw new Cpu80386FaultException(10, "SS zadania wskazuje segment kodu.", SelectorErrorCode(nextSs));
        if (((stack.AccessRights >> 5) & 3) != newCpl)
            throw new Cpu80386FaultException(12, "DPL SS zadania nie odpowiada CPL.", SelectorErrorCode(nextSs));
        if ((nextSs & 3) != newCpl)
            throw new Cpu80386FaultException(13, "RPL SS zadania nie odpowiada CPL.", SelectorErrorCode(nextSs));
        State.SsCache = stack;

        Cpu80386SegmentCache LoadTaskData(ushort dataSelector, out uint dataAddress)
        {
            dataAddress = 0;
            if ((dataSelector & 0xFFFC) == 0) return default;
            if (!TryReadDescriptor(dataSelector, out var data, out var dataType, out dataAddress)
                || (data.AccessRights & 0x10) == 0 || ((dataType & 8) != 0 && (dataType & 2) == 0))
                throw new Cpu80386FaultException(13, "TSS zawiera nieprawidłowy selektor segmentu danych.", SelectorErrorCode(dataSelector));
            var dataDpl = (byte)((data.AccessRights >> 5) & 3);
            var conforming = (dataType & 0x18) == 0x18 && (dataType & 4) != 0;
            if (conforming ? dataDpl > newCpl : dataDpl < newCpl || dataDpl < (dataSelector & 3))
                throw new Cpu80386FaultException(13, "Naruszenie praw segmentu danych w TSS.", SelectorErrorCode(dataSelector));
            if ((data.AccessRights & 0x80) == 0)
                throw new Cpu80386FaultException(11, "Segment danych zadania nie jest obecny.", SelectorErrorCode(dataSelector));
            return data;
        }
        State.EsCache = MarkTaskDataAccessed(LoadTaskData(nextEs, out var esAddress), esAddress);
        State.DsCache = MarkTaskDataAccessed(LoadTaskData(nextDs, out var dsAddress), dsAddress);
        State.FsCache = MarkTaskDataAccessed(LoadTaskData(nextFs, out var fsAddress), fsAddress);
        State.GsCache = MarkTaskDataAccessed(LoadTaskData(nextGs, out var gsAddress), gsAddress);
        if ((code.AccessRights & 1) == 0) { LinearBus.Write(codeAddress + 5, (byte)(code.AccessRights | 1)); State.CsCache = code with { AccessRights = (byte)(code.AccessRights | 1) }; }
        if ((stack.AccessRights & 1) == 0) { LinearBus.Write(stackAddress + 5, (byte)(stack.AccessRights | 1)); State.SsCache = stack with { AccessRights = (byte)(stack.AccessRights | 1) }; }
        }
    }

    private Cpu80386SegmentCache MarkTaskDataAccessed(Cpu80386SegmentCache cache, uint address)
    {
        if (!cache.Valid || (cache.AccessRights & 1) != 0) return cache;
        var access = (byte)(cache.AccessRights | 1);
        LinearBus.Write(address + 5, access);
        return cache with { AccessRights = access };
    }

    private uint DescriptorAddress(ushort selector) => unchecked(((selector & 4) != 0 ? State.LdtrCache.Base : State.GdtrBase) + (uint)(selector & 0xFFF8));

    private void CheckIoPermission(ushort port, int width)
    {
        if (!TryCheckIoPermission(port, width))
            throw new Cpu80386FaultException(_pendingFaultVector, _pendingFaultMessage!, _pendingFaultErrorCode);
    }

    private bool TryCheckIoPermission(ushort port, int width)
    {
        if ((State.CR0 & 1) == 0) return true;
        // V86 (VM=1): IOPL nie zwalnia z bitmapy I/O w TSS.
        if ((State.RawEflags & 0x20000) == 0 && CurrentPrivilegeLevel <= ((State.RawEflags >> 12) & 3)) return true;
        if (!State.TrCache.Valid || State.IoMapBase > State.TrCache.Limit)
            return SetPendingFault(13, "Brak mapy uprawnień I/O.");
        var bytes = width >> 3;
        for (var i = 0; i < bytes; i++)
        {
            var currentPort = unchecked((ushort)(port + i));
            var mapOffset = (uint)State.IoMapBase + (uint)(currentPort >> 3);
            if (mapOffset > State.TrCache.Limit || (SystemLinearBus.Read(State.TrCache.Base + mapOffset) & (1 << (currentPort & 7))) != 0)
                return SetPendingFault(13, "Bitmapa TSS blokuje port I/O.");
        }
        return true;
    }
}
