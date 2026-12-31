using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80386;

internal class Cpu80386FaultException(byte vector, string message, ushort errorCode = 0) : Exception(message)
{
    public byte Vector { get; } = vector;
    public ushort ErrorCode { get; } = errorCode;
}

public sealed partial class Cpu80386
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void RefreshA20()
    {
        if (_directRamBus is null) return;
        var enabled = _directRamBus.A20Enabled;
        if (enabled == _cachedA20Enabled) return;
        _cachedA20Enabled = enabled;
        FlushTlb();
    }

    // perf-reviewed 2026-12-07: direct dense RAM accesses for physical data; best stage run real 639.6 -> 615.0 ms and V86 paged 701.8 -> 665.2 ms; final confirmation 639.6 -> 634.4 ms and 701.8 -> 673.0 ms, 40 B each.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool IsDirectRam(uint address, uint size) => _denseRam is { } ram
        && ((ulong)address + size <= _lowRamEnd && (ulong)address + size <= (uint)ram.Length
            || (address >= _highRamStart && (ulong)address + size <= (uint)ram.Length && _cachedA20Enabled));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte ReadPhysicalByte(uint address) => IsDirectRam(address, 1) ? Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)address) : _physicalBus.Read(address);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ushort ReadPhysicalWord(uint address) => IsDirectRam(address, 2) ? Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)address)) : _physicalBus.ReadWord(address);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ReadPhysicalDword(uint address) => IsDirectRam(address, 4) ? Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)address)) : _physicalBus.ReadDword(address);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ulong ReadPhysicalQword(uint address) => IsDirectRam(address, 8)
        ? Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)address))
        : _physicalBus.ReadDword(address) | ((ulong)_physicalBus.ReadDword(unchecked(address + 4)) << 32);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WritePhysicalByte(uint address, byte value) { if (IsDirectRam(address, 1)) Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)address) = value; else _physicalBus.Write(address, value); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WritePhysicalWord(uint address, ushort value) { if (IsDirectRam(address, 2)) Unsafe.WriteUnaligned(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)address), value); else _physicalBus.WriteWord(address, value); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WritePhysicalDword(uint address, uint value) { if (IsDirectRam(address, 4)) Unsafe.WriteUnaligned(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)address), value); else _physicalBus.WriteDword(address, value); }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte ReadSystemByte(uint address) => ReadPhysicalByte((int)State.CR0 >= 0 ? address : TranslateLinearReadPaged(address, supervisor: true));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ushort ReadSystemWord(uint address) => (int)State.CR0 >= 0
        ? ReadPhysicalWord(address)
        : (address & 0xFFFu) <= 0xFFEu
            ? ReadPhysicalWord(TranslateLinearReadPaged(address, supervisor: true))
            : _pagedSystemLinearBus.ReadWord(address);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ReadSystemDword(uint address) => (int)State.CR0 >= 0
        ? ReadPhysicalDword(address)
        : (address & 0xFFFu) <= 0xFFCu
            ? ReadPhysicalDword(TranslateLinearReadPaged(address, supervisor: true))
            : _pagedSystemLinearBus.ReadDword(address);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ulong ReadSystemQword(uint address)
    {
        if ((int)State.CR0 >= 0) return ReadPhysicalQword(address);
        if ((address & 0xFFFu) <= 0xFF8u)
            return ReadPhysicalQword(TranslateLinearReadPaged(address, supervisor: true));
        return _pagedSystemLinearBus.ReadDword(address) | ((ulong)_pagedSystemLinearBus.ReadDword(unchecked(address + 4)) << 32);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteSystemByte(uint address, byte value) => WritePhysicalByte((int)State.CR0 >= 0 ? address : TranslateLinearWritePaged(address, supervisor: true), value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteSystemWord(uint address, ushort value)
    {
        if ((int)State.CR0 >= 0) { WritePhysicalWord(address, value); return; }
        if ((address & 0xFFFu) <= 0xFFEu) WritePhysicalWord(TranslateLinearWritePaged(address, supervisor: true), value);
        else _pagedSystemLinearBus.WriteWord(address, value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteSystemDword(uint address, uint value)
    {
        if ((int)State.CR0 >= 0) { WritePhysicalDword(address, value); return; }
        if ((address & 0xFFFu) <= 0xFFCu) WritePhysicalDword(TranslateLinearWritePaged(address, supervisor: true), value);
        else _pagedSystemLinearBus.WriteDword(address, value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint WidthMask(int width) => width == 32 ? uint.MaxValue : (1u << width) - 1;
    private static long Signed(uint value, int width) => width == 32 ? (int)value : width == 16 ? (short)value : (sbyte)value;

    private uint General(int index) => State.Gpr[index];

    private void SetGeneral(int index, uint value) => State.Gpr[index] = value;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ReadRegister(int index, int width) => width == 8
        ? (State.Gpr[index & 3] >> ((index & 4) << 1)) & 0xFF
        : State.Gpr[index] & WidthMask(width);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteRegister(int index, int width, uint value)
    {
        if (width == 8)
        {
            var shift = (index & 4) << 1;
            var register = index & 3;
            State.Gpr[register] = (State.Gpr[register] & ~(0xFFu << shift)) | ((value & 0xFF) << shift);
        }
        else if (width == 32)
        {
            State.Gpr[index] = value;
        }
        else
        {
            State.Gpr[index] = (State.Gpr[index] & 0xFFFF0000) | (value & 0xFFFF);
        }
    }

    private Cpu80386SegmentCache SegmentCache(Cpu80386SegmentRegister segment) => State.SegmentCaches[(int)segment];

    private ushort SegmentSelector(int segment) => State.SegmentSelectors[segment];

    private void LoadRealSegment(int segment, ushort selector)
    {
        var access = segment == 1 ? (byte)0x9B : (byte)0x93;
        State.SegmentSelectors[segment] = selector;
        // Prawdziwy 386 w trybie rzeczywistym zmienia tylko selektor i bazę; limit zostaje z ostatniego deskryptora
        // ("unreal mode": HIMEM.SYS ładuje selektor 4 GB w trybie chronionym, wraca do rzeczywistego i kopiuje rep movsd
        // powyżej 1 MB). W V86 limit jest zawsze 64 KB.
        var v86 = (State.CR0 & 1) != 0;
        var previous = State.SegmentCaches[segment];
        var limit = v86 || !previous.Valid ? 0xFFFFu : previous.Limit;
        State.SegmentCaches[segment] = new(selector, (uint)selector << 4, limit, access, false, !v86 && previous.Granularity && limit > 0xFFFF, true);
        if (segment == 1) State.ProtectedModeEntryCplZero = false;
    }

    private void LoadSegment(int segment, ushort selector)
    {
        if ((State.CR0 & 1) == 0 || (State.SystemEflags & 0x20000) != 0)
        {
            LoadRealSegment(segment, selector);
            if (_is486) _extraCycles += 2;
            return;
        }
        if (segment == 1) throw new Cpu80386FaultException(6, "MOV nie może ładować CS.");

        Cpu80386SegmentCache cache;
        uint descriptorAddress = 0;
        byte type = 0;
        if ((selector & 0xFFF8) == 0)
        {
            if (segment == 2) throw new Cpu80386FaultException(13, "SS nie może mieć pustego selektora.");
            cache = default;
        }
        else
        {
            if (!TryReadDescriptor(selector, out cache, out type, out descriptorAddress)
                || (cache.AccessRights & 0x10) == 0)
                throw new Cpu80386FaultException(13, "Selektor segmentu wskazuje nieprawidłowy deskryptor.", SelectorErrorCode(selector));

            var access = cache.AccessRights;
            var dpl = (access >> 5) & 3;
            var cpl = CurrentPrivilegeLevel;
            var rpl = selector & 3;
            var code = (type & 8) != 0;
            var conforming = code && (type & 4) != 0;
            var readable = !code || (type & 2) != 0;
            if (segment == 2)
            {
                if (code || (type & 2) == 0 || dpl != cpl || rpl != cpl)
                    throw new Cpu80386FaultException(13, "SS wymaga zapisywalnego segmentu danych o zgodnym DPL/RPL/CPL.", SelectorErrorCode(selector));
                if ((access & 0x80) == 0) throw new Cpu80386FaultException(12, "Segment stosu SS nie jest obecny.", SelectorErrorCode(selector));
            }
            else
            {
                if (!readable || (conforming ? dpl > cpl : dpl < cpl || dpl < rpl))
                    throw new Cpu80386FaultException(13, "Naruszenie praw przy ładowaniu rejestru segmentowego.", SelectorErrorCode(selector));
                if ((access & 0x80) == 0) throw new Cpu80386FaultException(11, "Segment danych nie jest obecny.", SelectorErrorCode(selector));
            }
            if ((type & 1) == 0)
            {
                access |= 1;
                LinearBus.Write(descriptorAddress + 5, access);
                cache = cache with { AccessRights = access };
            }
        }

        State.SegmentSelectors[segment] = selector;
        State.SegmentCaches[segment] = cache;
        // Intel i486 Data Sheet Table 10.1 (PM MOV Sreg = 9 clocks); Intel 80386 PRM Ch. 17 (PM MOV Sreg = 18 clocks).
        _extraCycles += _is486 ? 8 : 16;
    }

    private uint CheckedAddress(Cpu80386SegmentRegister segment, uint offset, int width, bool write = false)
    {
        ref readonly var cache = ref State.SegmentCaches[(int)segment];
        if (cache.Valid && (cache.AccessRights & 0x1E) == 0x12)
        {
            if ((ulong)offset + (uint)((width >> 3) - 1) <= cache.Limit)
            {
                var address = unchecked(cache.Base + offset);
                if (!CheckAlignment(address, width))
                    throw new Cpu80386FaultException(17, "Niewyrównany dostęp do pamięci (#AC).", 0);
                return address;
            }
            throw new Cpu80386FaultException(segment == Cpu80386SegmentRegister.SS ? (byte)12 : (byte)13, "Operand przekracza limit segmentu.");
        }
        ValidateSegmentAddress(cache, segment, offset, width, write, (State.CR0 & 1) != 0 && (State.SystemEflags & 0x20000) == 0);
        var linearAddress = unchecked(cache.Base + offset);
        if (!CheckAlignment(linearAddress, width))
            throw new Cpu80386FaultException(17, "Niewyrównany dostęp do pamięci (#AC).", 0);
        return linearAddress;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryCheckedAddress(Cpu80386SegmentRegister segment, uint offset, int width, bool write, out uint linearAddress)
    {
        ref readonly var cache = ref State.SegmentCaches[(int)segment];
        var extra = (uint)((width >> 3) - 1);
        var limit = cache.Limit;
        if (cache.Valid && (cache.AccessRights & 0x1E) == 0x12 && limit >= extra && offset <= limit - extra)
        {
            linearAddress = unchecked(cache.Base + offset);
            return (!_is486 || (State.CR0 & 0x40000u) == 0) || CheckAlignmentSlow(linearAddress, width);
        }
        return TryCheckedAddressSlow(segment, offset, width, write, out linearAddress);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryCheckedAddressSlow(Cpu80386SegmentRegister segment, uint offset, int width, bool write, out uint linearAddress)
    {
        ref readonly var cache = ref State.SegmentCaches[(int)segment];
        var protectedMode = (State.CR0 & 1) != 0 && (State.SystemEflags & 0x20000) == 0;
        var vector = segment == Cpu80386SegmentRegister.SS ? (byte)12 : (byte)13;
        if (!cache.Valid)
        {
            linearAddress = 0;
            return SetPendingFault(vector, "Użyto nieważnego selektora segmentu.");
        }
        var rights = cache.AccessRights;
        var code = (rights & 0x18) == 0x18;
        var readable = !code || (rights & 2) != 0;
        var writable = !code && (rights & 2) != 0;
        if (protectedMode && (write ? !writable : !readable))
        {
            linearAddress = 0;
            return SetPendingFault(vector, "Niedozwolony dostęp do segmentu.");
        }
        var last = (ulong)offset + (uint)((width >> 3) - 1);
        var expandDown = !code && (rights & 4) != 0;
        var upperBound = cache.Default32Bit ? uint.MaxValue : 0xFFFFu;
        if (expandDown ? offset <= cache.Limit || last > upperBound : last > cache.Limit)
        {
            linearAddress = 0;
            return SetPendingFault(vector, "Operand przekracza limit segmentu.");
        }
        linearAddress = unchecked(cache.Base + offset);
        return CheckAlignment(linearAddress, width);
    }

    private bool AlignmentCheckEnabled => _is486 && (State.CR0 & 0x40000u) != 0
        && (State.SystemEflags & 0x40000u) != 0 && CurrentPrivilegeLevel == 3;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool CheckAlignment(uint linearAddress, int width)
    {
        if (!_is486 || (State.CR0 & 0x40000u) == 0) return true;
        return CheckAlignmentSlow(linearAddress, width);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool CheckAlignmentSlow(uint linearAddress, int width)
    {
        if ((State.SystemEflags & 0x40000u) == 0 || CurrentPrivilegeLevel != 3) return true;
        var mask = width switch
        {
            16 => 1u,
            32 => 3u,
            48 => 1u,
            >= 64 => 7u,
            _ => 0u
        };
        if (mask == 0 || (linearAddress & mask) == 0) return true;
        return SetPendingFault(17, "Niewyrównany dostęp do pamięci (#AC)");
    }

    private static void ValidateSegmentAddress(Cpu80386SegmentCache cache, Cpu80386SegmentRegister segment, uint offset, int width, bool write, bool protectedMode)
    {
        var vector = segment == Cpu80386SegmentRegister.SS ? (byte)12 : (byte)13;
        if (!cache.Valid) throw new Cpu80386FaultException(vector, "Użyto nieważnego selektora segmentu.");
        var rights = cache.AccessRights;
        var code = (rights & 0x18) == 0x18;
        var readable = !code || (rights & 2) != 0;
        var writable = !code && (rights & 2) != 0;
        if (protectedMode && (write ? !writable : !readable))
            throw new Cpu80386FaultException(vector, "Niedozwolony dostęp do segmentu.");

        // PRM 14.7: check the entire operand before any bus access; expand-down segments exclude [0, limit].
        var last = (ulong)offset + (uint)(width / 8 - 1);
        var expandDown = !code && (rights & 4) != 0;
        var upperBound = cache.Default32Bit ? uint.MaxValue : 0xFFFFu;
        if (expandDown ? offset <= cache.Limit || last > upperBound : last > cache.Limit)
            throw new Cpu80386FaultException(vector, "Operand przekracza limit segmentu.");
    }

    private uint StackAddressMask
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (State.CR0 & 1) != 0 && State.SsCache.Default32Bit ? uint.MaxValue : 0xFFFFu;
    }

    private uint StackPointer
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => StackAddressMask == uint.MaxValue ? State.Gpr[4] : (ushort)State.Gpr[4];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SetStackPointer(uint value)
    {
        if (StackAddressMask == uint.MaxValue) State.Gpr[4] = value;
        else State.Gpr[4] = (State.Gpr[4] & 0xFFFF0000) | (ushort)value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private byte ReadLinearByte(uint address)
    {
        if ((int)State.CR0 >= 0) return ReadPhysicalByte(address);
        var user = IsUserPagingMode;
        var linearPage = address >> 12;
        ref readonly var cached = ref _tlb[(int)(linearPage & (TlbEntries - 1))];
        var required = user ? (byte)(TlbUserAccessible | TlbDirectRam) : TlbDirectRam;
        if (cached.Generation == _tlbGeneration && cached.LinearPage == linearPage && (cached.Flags & required) == required)
            return Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)(cached.PhysicalPage | (address & 0xFFFu)));
        return ReadPhysicalByte(TranslateLinearReadPaged(address, supervisor: false));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ushort ReadLinearWord(uint address)
    {
        if ((int)State.CR0 >= 0) return ReadPhysicalWord(address);
        var off = address & 0xFFFu;
        if (off > 0xFFEu) return _pagedLinearBus.ReadWord(address);
        var user = IsUserPagingMode;
        var linearPage = address >> 12;
        ref readonly var cached = ref _tlb[(int)(linearPage & (TlbEntries - 1))];
        var required = user ? (byte)(TlbUserAccessible | TlbDirectRam) : TlbDirectRam;
        if (cached.Generation == _tlbGeneration && cached.LinearPage == linearPage && (cached.Flags & required) == required)
            return Unsafe.ReadUnaligned<ushort>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)(cached.PhysicalPage | off)));
        return ReadPhysicalWord(TranslateLinearReadPaged(address, supervisor: false));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ReadLinearDword(uint address)
    {
        if ((int)State.CR0 >= 0) return ReadPhysicalDword(address);
        var off = address & 0xFFFu;
        if (off > 0xFFCu) return _pagedLinearBus.ReadDword(address);
        var user = IsUserPagingMode;
        var linearPage = address >> 12;
        ref readonly var cached = ref _tlb[(int)(linearPage & (TlbEntries - 1))];
        var required = user ? (byte)(TlbUserAccessible | TlbDirectRam) : TlbDirectRam;
        if (cached.Generation == _tlbGeneration && cached.LinearPage == linearPage && (cached.Flags & required) == required)
            return Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)(cached.PhysicalPage | off)));
        return ReadPhysicalDword(TranslateLinearReadPaged(address, supervisor: false));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteLinearByte(uint address, byte value)
    {
        if ((int)State.CR0 >= 0) { WritePhysicalByte(address, value); return; }
        var user = IsUserPagingMode;
        var linearPage = address >> 12;
        ref readonly var cached = ref _tlb[(int)(linearPage & (TlbEntries - 1))];
        var required = user
            ? (byte)(TlbUserAccessible | TlbWritable | TlbDirty | TlbDirectRam)
            : (_is486 && (State.CR0 & 0x10000u) != 0 ? (byte)(TlbWritable | TlbDirty | TlbDirectRam) : (byte)(TlbDirty | TlbDirectRam));
        if (cached.Generation == _tlbGeneration && cached.LinearPage == linearPage && (cached.Flags & required) == required)
        {
            Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)(cached.PhysicalPage | (address & 0xFFFu))) = value;
            return;
        }
        WritePhysicalByte(TranslateLinearWritePaged(address, supervisor: false), value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteLinearWord(uint address, ushort value)
    {
        if ((int)State.CR0 >= 0) { WritePhysicalWord(address, value); return; }
        var off = address & 0xFFFu;
        if (off > 0xFFEu) { _pagedLinearBus.WriteWord(address, value); return; }
        var user = IsUserPagingMode;
        var linearPage = address >> 12;
        ref readonly var cached = ref _tlb[(int)(linearPage & (TlbEntries - 1))];
        var required = user
            ? (byte)(TlbUserAccessible | TlbWritable | TlbDirty | TlbDirectRam)
            : (_is486 && (State.CR0 & 0x10000u) != 0 ? (byte)(TlbWritable | TlbDirty | TlbDirectRam) : (byte)(TlbDirty | TlbDirectRam));
        if (cached.Generation == _tlbGeneration && cached.LinearPage == linearPage && (cached.Flags & required) == required)
        {
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)(cached.PhysicalPage | off)), value);
            return;
        }
        WritePhysicalWord(TranslateLinearWritePaged(address, supervisor: false), value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteLinearDword(uint address, uint value)
    {
        if ((int)State.CR0 >= 0) { WritePhysicalDword(address, value); return; }
        var off = address & 0xFFFu;
        if (off > 0xFFCu) { _pagedLinearBus.WriteDword(address, value); return; }
        var user = IsUserPagingMode;
        var linearPage = address >> 12;
        ref readonly var cached = ref _tlb[(int)(linearPage & (TlbEntries - 1))];
        var required = user
            ? (byte)(TlbUserAccessible | TlbWritable | TlbDirty | TlbDirectRam)
            : (_is486 && (State.CR0 & 0x10000u) != 0 ? (byte)(TlbWritable | TlbDirty | TlbDirectRam) : (byte)(TlbDirty | TlbDirectRam));
        if (cached.Generation == _tlbGeneration && cached.LinearPage == linearPage && (cached.Flags & required) == required)
        {
            Unsafe.WriteUnaligned(ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(_denseRam!), (nint)(cached.PhysicalPage | off)), value);
            return;
        }
        WritePhysicalDword(TranslateLinearWritePaged(address, supervisor: false), value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ReadLinear(uint address, int width) => width switch
    {
        8 => ReadLinearByte(address),
        16 => ReadLinearWord(address),
        _ => ReadLinearDword(address)
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteLinear(uint address, int width, uint value)
    {
        switch (width)
        {
            case 8: WriteLinearByte(address, (byte)value); break;
            case 16: WriteLinearWord(address, (ushort)value); break;
            default: WriteLinearDword(address, value); break;
        }
    }

    private uint ReadOperand(Cpu80386RmOperand operand, int width)
    {
        if (operand.IsRegister) return ReadRegister(operand.RegisterIndex, width);
        var address = CheckedAddress(operand.Segment, operand.Offset, width);
        return ReadLinear(address, width);
    }

    private void WriteOperand(Cpu80386RmOperand operand, int width, uint value)
    {
        if (operand.IsRegister) { WriteRegister(operand.RegisterIndex, width, value); return; }
        var address = CheckedAddress(operand.Segment, operand.Offset, width, write: true);
        WriteLinear(address, width, value);
    }

    private bool TryReadOperand(Cpu80386RmOperand operand, int width, out uint value)
    {
        if (operand.IsRegister)
        {
            value = ReadRegister(operand.RegisterIndex, width);
            return true;
        }
        if (!TryCheckedAddress(operand.Segment, operand.Offset, width, write: false, out var address))
        {
            value = 0;
            return false;
        }
        value = ReadLinear(address, width);
        return true;
    }

    private bool TryWriteOperand(Cpu80386RmOperand operand, int width, uint value)
    {
        if (operand.IsRegister)
        {
            WriteRegister(operand.RegisterIndex, width, value);
            return true;
        }
        if (!TryCheckedAddress(operand.Segment, operand.Offset, width, write: true, out var address))
            return false;
        WriteLinear(address, width, value);
        return true;
    }

    private uint Input(ushort port, int width)
    {
        CheckIoPermission(port, width);
        return InputCore(port, width);
    }

    private bool TryInput(ushort port, int width, out uint value)
    {
        if (!TryCheckIoPermission(port, width))
        {
            value = 0;
            return false;
        }
        value = InputCore(port, width);
        return true;
    }

    private uint InputCore(ushort port, int width)
    {
        if (width == 8) return Ports.In(port);
        uint low = _wordPorts is not null ? _wordPorts.InWord(port)
            : (uint)(Ports.In(port) | (Ports.In(unchecked((ushort)(port + 1))) << 8));
        if (width == 16) return low;
        var highPort = unchecked((ushort)(port + 2));
        uint high = _wordPorts is not null ? _wordPorts.InWord(highPort)
            : (uint)(Ports.In(highPort) | (Ports.In(unchecked((ushort)(port + 3))) << 8));
        return low | (high << 16);
    }

    private void Output(ushort port, int width, uint value)
    {
        CheckIoPermission(port, width);
        OutputCore(port, width, value);
    }

    private bool TryOutput(ushort port, int width, uint value)
    {
        if (!TryCheckIoPermission(port, width)) return false;
        OutputCore(port, width, value);
        return true;
    }

    private void OutputCore(ushort port, int width, uint value)
    {
        if (width == 8)
        {
            Ports.Out(port, (byte)value);
        }
        else if (_wordPorts is not null)
        {
            _wordPorts.OutWord(port, (ushort)value);
            if (width == 32) _wordPorts.OutWord(unchecked((ushort)(port + 2)), (ushort)(value >> 16));
        }
        else
        {
            for (var i = 0; i < width / 8; i++) Ports.Out(unchecked((ushort)(port + i)), (byte)(value >> (8 * i)));
        }
        RefreshA20();
    }
}
