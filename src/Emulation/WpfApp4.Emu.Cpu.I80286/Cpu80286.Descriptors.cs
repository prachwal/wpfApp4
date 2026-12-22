namespace WpfApp4.Emu.Cpu.I80286;

public sealed partial class Cpu80286
{
    // The old real-mode CS remains visible until the first protected code load.
    private int CurrentPrivilegeLevel => _state.ProtectedModeEntryPending ? 0 : _state.CS & 3;

    private bool CheckIoPrivilege()
    {
        if (!_state.ProtectedModeEnabled || CurrentPrivilegeLevel <= _state.IOPL) return true;
        ServiceProtectedFault(13, 0);
        return false;
    }

    private bool TryReadDescriptor(ushort selector, out Cpu80286SegmentCache descriptor, out uint address)
    {
        descriptor = default;
        address = 0;
        if ((selector & 0xFFF8) == 0) return false;

        uint tableBase;
        ushort tableLimit;
        if ((selector & 4) == 0)
        {
            tableBase = _state.GdtrBase;
            tableLimit = _state.GdtrLimit;
        }
        else
        {
            if (!_state.LdtrCache.Valid) return false;
            tableBase = _state.LdtrCache.Base;
            tableLimit = _state.LdtrCache.Limit;
        }

        uint offset = (uint)(selector & 0xFFF8);
        if (offset + 7 > tableLimit) return false;
        address = (tableBase + offset) & 0x00FF_FFFF;
        byte limitLow = _bus.Read(address);
        byte limitHigh = _bus.Read((address + 1) & 0x00FF_FFFF);
        byte baseLow = _bus.Read((address + 2) & 0x00FF_FFFF);
        byte baseMid = _bus.Read((address + 3) & 0x00FF_FFFF);
        byte baseHigh = _bus.Read((address + 4) & 0x00FF_FFFF);
        byte access = _bus.Read((address + 5) & 0x00FF_FFFF);
        descriptor = new Cpu80286SegmentCache(
            selector,
            (uint)(baseLow | (baseMid << 8) | (baseHigh << 16)),
            (ushort)(limitLow | (limitHigh << 8)),
            access,
            true);
        return true;
    }

    private static ushort SelectorErrorCode(ushort selector) => (ushort)(selector & 0xFFFC);

    private bool DescriptorVisible(Cpu80286SegmentCache descriptor, ushort selector)
    {
        byte access = descriptor.AccessRights;
        int dpl = (access >> 5) & 3;
        bool conformingCode = (access & 0x1C) == 0x1C;
        return conformingCode || dpl >= CurrentPrivilegeLevel && dpl >= (selector & 3);
    }

    private bool VerifySelector(ushort selector, bool write)
    {
        if (!TryReadDescriptor(selector, out var descriptor, out _)) return false;
        byte access = descriptor.AccessRights;
        if ((access & 0x10) == 0) return false;
        bool code = (access & 0x08) != 0;
        if (write && (code || (access & 0x02) == 0)) return false;
        if (!write && code && (access & 0x02) == 0) return false;
        return DescriptorVisible(descriptor, selector);
    }

    private void LoadLocalDescriptorTable(ushort selector)
    {
        if ((selector & 0xFFF8) == 0)
        {
            _state.LdtrSelector = 0;
            _state.LdtrCache = default;
            return;
        }
        if ((selector & 4) != 0 || !TryReadDescriptor(selector, out var descriptor, out _))
        {
            ServiceProtectedFault(13, SelectorErrorCode(selector));
            return;
        }
        if ((descriptor.AccessRights & 0x1F) != 0x02)
        {
            ServiceProtectedFault(13, SelectorErrorCode(selector));
            return;
        }
        if ((descriptor.AccessRights & 0x80) == 0)
        {
            ServiceProtectedFault(11, SelectorErrorCode(selector));
            return;
        }
        _state.LdtrSelector = selector;
        _state.LdtrCache = descriptor;
    }

    private void LoadTaskRegister(ushort selector)
    {
        if ((selector & 4) != 0 || !TryReadDescriptor(selector, out var descriptor, out _))
        {
            ServiceProtectedFault(13, SelectorErrorCode(selector));
            return;
        }
        if ((descriptor.AccessRights & 0x1F) != 0x01)
        {
            ServiceProtectedFault(13, SelectorErrorCode(selector));
            return;
        }
        if ((descriptor.AccessRights & 0x80) == 0)
        {
            ServiceProtectedFault(11, SelectorErrorCode(selector));
            return;
        }
        _bus.Write(address: DescriptorAddress(selector), value: (byte)(descriptor.AccessRights | 0x02));
        _state.TrSelector = selector;
        _state.TrCache = descriptor with { AccessRights = (byte)(descriptor.AccessRights | 0x02) };
    }

    private void SwitchTask(ushort selector, bool nested, bool returning = false)
    {
        ushort errorCode = (ushort)(selector & 0xFFFC);
        if ((selector & 4) != 0 || !TryReadDescriptor(selector, out var nextTask, out uint nextAddress))
        {
            ServiceProtectedFault(10, errorCode);
            return;
        }
        byte nextType = (byte)(nextTask.AccessRights & 0x0F);
        if ((nextTask.AccessRights & 0x10) != 0 || (returning ? nextType != 3 : nextType != 1))
        {
            ServiceProtectedFault(10, errorCode);
            return;
        }
        if ((nextTask.AccessRights & 0x80) == 0)
        {
            ServiceProtectedFault(11, errorCode);
            return;
        }
        if (nextTask.Limit < 0x2B)
        {
            ServiceProtectedFault(10, errorCode);
            return;
        }
        if (!_state.TrCache.Valid || _state.TrCache.Limit < 0x2B)
        {
            ServiceProtectedFault(10, (ushort)(_state.TrSelector & 0xFFFC));
            return;
        }

        uint oldBase = _state.TrCache.Base;
        if (!returning)
        {
            WriteTaskWord(oldBase, 14, _state.IP);
            WriteTaskWord(oldBase, 16, _state.Flags);
            WriteTaskWord(oldBase, 18, _state.AX);
            WriteTaskWord(oldBase, 20, _state.CX);
            WriteTaskWord(oldBase, 22, _state.DX);
            WriteTaskWord(oldBase, 24, _state.BX);
            WriteTaskWord(oldBase, 26, _state.SP);
            WriteTaskWord(oldBase, 28, _state.BP);
            WriteTaskWord(oldBase, 30, _state.SI);
            WriteTaskWord(oldBase, 32, _state.DI);
            WriteTaskWord(oldBase, 34, _state.ES);
            WriteTaskWord(oldBase, 36, _state.CS);
            WriteTaskWord(oldBase, 38, _state.SS);
            WriteTaskWord(oldBase, 40, _state.DS);
            WriteTaskWord(oldBase, 42, _state.LdtrSelector);
        }
        if (nested) WriteTaskWord(nextTask.Base, 0, _state.TrSelector);

        if (!nested)
        {
            byte oldAccess = (byte)((_state.TrCache.AccessRights & 0xF0) | 1);
            _bus.Write(DescriptorAddress(_state.TrSelector), oldAccess);
        }
        byte busyAccess = (byte)((nextTask.AccessRights & 0xF0) | 3);
        _bus.Write((nextAddress + 5) & 0x00FF_FFFF, busyAccess);
        _state.TrSelector = selector;
        _state.TrCache = nextTask with { AccessRights = busyAccess };
        _state.MachineStatusWord |= 0x0008;

        uint baseAddress = nextTask.Base;
        ushort taskIp = ReadTaskWord(baseAddress, 14);
        ushort taskFlags = ReadTaskWord(baseAddress, 16);
        _state.AX = ReadTaskWord(baseAddress, 18);
        _state.CX = ReadTaskWord(baseAddress, 20);
        _state.DX = ReadTaskWord(baseAddress, 22);
        _state.BX = ReadTaskWord(baseAddress, 24);
        _state.SP = ReadTaskWord(baseAddress, 26);
        _state.BP = ReadTaskWord(baseAddress, 28);
        _state.SI = ReadTaskWord(baseAddress, 30);
        _state.DI = ReadTaskWord(baseAddress, 32);
        ushort taskEs = ReadTaskWord(baseAddress, 34);
        ushort taskCs = ReadTaskWord(baseAddress, 36);
        ushort taskSs = ReadTaskWord(baseAddress, 38);
        ushort taskDs = ReadTaskWord(baseAddress, 40);
        ushort taskLdtr = ReadTaskWord(baseAddress, 42);

        _state.CS = taskCs;
        _state.ProtectedModeEntryPending = false;
        _state.Flags = nested ? (ushort)(taskFlags | 0x4000) : taskFlags;
        _state.IP = taskIp;
        if (!TryValidateTaskCode(taskCs, taskIp, out var code, out uint codeAddress)) return;
        _state.CS = (ushort)((taskCs & 0xFFFC) | (taskCs & 3));
        _state.CsCache = code with { Selector = _state.CS };
        if (!TryValidateTaskStack(taskSs, out var stack, out uint stackAddress)) return;
        _state.SS = taskSs;
        _state.SsCache = stack with { Selector = taskSs };
        _state.ES = taskEs;
        _state.DS = taskDs;
        LoadTaskDataSegment(0, taskEs);
        LoadTaskDataSegment(3, taskDs);
        LoadLocalDescriptorTable(taskLdtr);
        if ((code.AccessRights & 1) == 0)
        {
            _bus.Write((codeAddress + 5) & 0x00FF_FFFF, (byte)(code.AccessRights | 1));
            _state.CsCache = _state.CsCache with { AccessRights = (byte)(code.AccessRights | 1) };
        }
        if ((stack.AccessRights & 1) == 0)
        {
            _bus.Write((stackAddress + 5) & 0x00FF_FFFF, (byte)(stack.AccessRights | 1));
            _state.SsCache = _state.SsCache with { AccessRights = (byte)(stack.AccessRights | 1) };
        }
    }

    private bool TryValidateTaskCode(ushort selector, ushort offset, out Cpu80286SegmentCache code, out uint address)
    {
        if (!TryReadDescriptor(selector, out code, out address) || (code.AccessRights & 0x18) != 0x18)
        {
            ServiceProtectedFault(10, (ushort)(selector & 0xFFFC));
            return false;
        }
        int cpl = selector & 3;
        int dpl = (code.AccessRights >> 5) & 3;
        bool conforming = (code.AccessRights & 0x04) != 0;
        if (conforming ? dpl > cpl : dpl != cpl)
        {
            ServiceProtectedFault(10, (ushort)(selector & 0xFFFC));
            return false;
        }
        if ((code.AccessRights & 0x80) == 0)
        {
            ServiceProtectedFault(11, (ushort)(selector & 0xFFFC));
            return false;
        }
        if (offset > code.Limit)
        {
            ServiceProtectedFault(10, 0);
            return false;
        }
        return true;
    }

    private bool TryValidateTaskStack(ushort selector, out Cpu80286SegmentCache stack, out uint address)
    {
        if (!TryReadDescriptor(selector, out stack, out address) || (selector & 3) != CurrentPrivilegeLevel ||
            ((stack.AccessRights >> 5) & 3) != CurrentPrivilegeLevel || (stack.AccessRights & 0x1A) != 0x12)
        {
            ServiceProtectedFault(10, (ushort)(selector & 0xFFFC));
            return false;
        }
        if ((stack.AccessRights & 0x80) == 0)
        {
            ServiceProtectedFault(12, (ushort)(selector & 0xFFFC));
            return false;
        }
        return true;
    }

    private void LoadTaskDataSegment(int segment, ushort selector)
    {
        if ((selector & 0xFFFC) == 0)
        {
            SetSegmentSelector(segment, selector, default);
            return;
        }
        if (!TryReadDescriptor(selector, out var descriptor, out uint address) || !DescriptorVisible(descriptor, selector) ||
            (descriptor.AccessRights & 0x10) == 0 ||
            ((descriptor.AccessRights & 0x08) != 0 && (descriptor.AccessRights & 0x02) == 0))
        {
            SetSegmentSelector(segment, 0, default);
            return;
        }
        if ((descriptor.AccessRights & 0x80) == 0)
        {
            ServiceProtectedFault(11, (ushort)(selector & 0xFFFC));
            return;
        }
        if ((descriptor.AccessRights & 1) == 0)
        {
            byte access = (byte)(descriptor.AccessRights | 1);
            _bus.Write((address + 5) & 0x00FF_FFFF, access);
            descriptor = descriptor with { AccessRights = access };
        }
        SetSegmentSelector(segment, selector, descriptor);
    }

    private ushort ReadTaskWord(uint baseAddress, int offset)
    {
        uint address = (baseAddress + (uint)offset) & 0x00FF_FFFF;
        return (ushort)(_bus.Read(address) | (_bus.Read((address + 1) & 0x00FF_FFFF) << 8));
    }

    private void WriteTaskWord(uint baseAddress, int offset, ushort value)
    {
        uint address = (baseAddress + (uint)offset) & 0x00FF_FFFF;
        _bus.Write(address, (byte)value);
        _bus.Write((address + 1) & 0x00FF_FFFF, (byte)(value >> 8));
    }

    private uint DescriptorAddress(ushort selector)
    {
        uint tableBase = (selector & 4) == 0 ? _state.GdtrBase : _state.LdtrCache.Base;
        return (tableBase + (uint)(selector & 0xFFF8) + 5) & 0x00FF_FFFF;
    }

    private void LoadProtectedCodeSegment(ushort selector, ushort offset)
    {
        if (!TryValidateProtectedCodeSegment(selector, offset, out var descriptor, out _, out byte vector, out ushort errorCode))
        {
            ServiceProtectedFault(vector, errorCode);
            return;
        }
        InstallProtectedCodeSegment(selector, offset, descriptor);
    }

    private bool TryValidateProtectedCodeSegment(ushort selector, ushort offset, out Cpu80286SegmentCache descriptor,
        out uint descriptorAddress, out byte faultVector, out ushort errorCode)
    {
        descriptor = default;
        faultVector = 13;
        errorCode = SelectorErrorCode(selector);
        if (!TryReadDescriptor(selector, out descriptor, out descriptorAddress))
        {
            descriptorAddress = 0;
            return false;
        }
        byte access = descriptor.AccessRights;
        bool conforming = (access & 0x0C) == 0x0C;
        int dpl = (access >> 5) & 3;
        int rpl = selector & 3;
        if ((access & 0x18) != 0x18 ||
            (conforming ? dpl > CurrentPrivilegeLevel : dpl != CurrentPrivilegeLevel || rpl > CurrentPrivilegeLevel))
        {
            return false;
        }
        if ((access & 0x80) == 0)
        {
            faultVector = 11;
            return false;
        }
        if (offset > descriptor.Limit)
        {
            errorCode = 0;
            return false;
        }
        if ((access & 1) == 0)
        {
            access |= 1;
            _bus.Write((descriptorAddress + 5) & 0x00FF_FFFF, access);
            descriptor = descriptor with { AccessRights = access };
        }
        return true;
    }

    private void InstallProtectedCodeSegment(ushort selector, ushort offset, Cpu80286SegmentCache descriptor)
    {
        selector = (ushort)((selector & 0xFFFC) | CurrentPrivilegeLevel);
        _state.CS = selector;
        _state.ProtectedModeEntryPending = false;
        descriptor = descriptor with { Selector = selector };
        _state.CsCache = descriptor;
        _state.IP = offset;
        FlushPrefetchQueue();
    }

    private void ServiceProtectedFault(byte vector, ushort errorCode)
    {
        ServiceFault(vector, errorCode);
    }
}
