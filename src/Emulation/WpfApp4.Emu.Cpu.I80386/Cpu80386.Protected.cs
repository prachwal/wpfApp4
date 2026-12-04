namespace WpfApp4.Emu.Cpu.I80386;

/// <summary>Protected-mode helpers used by 386 control-register transitions and far control transfers.</summary>
public sealed partial class Cpu80386
{
    private byte CurrentPrivilegeLevel => (State.RawEflags & 0x20000) != 0 ? (byte)3 : State.ProtectedModeEntryCplZero ? (byte)0 : (byte)(State.SegmentSelectors[1] & 3);
    private static ushort SelectorErrorCode(ushort selector) => (ushort)(selector & 0xFFFC);

    private bool TryReadDescriptor(ushort selector, out Cpu80386SegmentCache cache, out byte type, out uint address,
        Cpu80386SegmentCache? ldtOverride = null)
    {
        cache = default;
        type = 0;
        address = 0;
        var tableOffset = (uint)(selector & 0xFFF8);
        uint tableBase;
        uint tableLimit;
        if ((selector & 4) == 0)
        {
            tableBase = State.GdtrBase;
            tableLimit = State.GdtrLimit;
        }
        else
        {
            var ldt = ldtOverride ?? State.LdtrCache;
            if (!ldt.Valid) return false;
            tableBase = ldt.Base;
            tableLimit = ldt.Limit;
        }
        if ((selector & 0xFFF8) == 0 || tableOffset + 7 > tableLimit) return false;

        address = unchecked(tableBase + tableOffset);
        var descriptor = SystemLinearBus.ReadDword(address) | ((ulong)SystemLinearBus.ReadDword(address + 4) << 32);
        var access = (byte)(descriptor >> 40);
        type = (byte)(access & 0x0F);
        var limit = (uint)((descriptor & 0xFFFF) | ((descriptor >> 32) & 0x000F0000));
        var flags = (byte)((descriptor >> 52) & 0x0F);
        var granularity = (flags & 8) != 0;
        if (granularity) limit = (limit << 12) | 0xFFF;
        var segmentBase = (uint)(((descriptor >> 16) & 0xFFFF) | ((descriptor >> 16) & 0xFF0000) | ((descriptor >> 32) & 0xFF000000));
        cache = new(selector, segmentBase, limit, access, (flags & 4) != 0, granularity, true);
        return true;
    }

    private bool DescriptorVisible(ushort selector, Cpu80386SegmentCache descriptor, byte type)
    {
        var access = descriptor.AccessRights;
        var dpl = (byte)((access >> 5) & 3);
        var cpl = CurrentPrivilegeLevel;
        var rpl = (byte)(selector & 3);
        var conformingCode = (access & 0x18) == 0x18 && (type & 4) != 0;
        return conformingCode ? dpl <= cpl : dpl >= cpl && dpl >= rpl;
    }

    private static bool IsLarValidDescriptor(byte type, bool system) => !system || type is 1 or 2 or 3 or 4 or 5 or 6 or 7 or 9 or 11 or 12 or 14 or 15;
    private static bool IsLslValidDescriptor(byte type, bool system) => !system || type is 1 or 2 or 3 or 9 or 11;

    private void LoadProtectedCodeSegment(ushort selector, uint targetOffset)
    {
        if (!TryReadDescriptor(selector, out var cache, out var type, out var address))
            throw new Cpu80386FaultException(13, "Nieprawidłowy selektor kodu 80386.", SelectorErrorCode(selector));
        var access = cache.AccessRights;
        if ((access & 0x10) == 0 || (type & 0x08) == 0)
            throw new Cpu80386FaultException(13, "Selektor nie wskazuje deskryptora kodu.", SelectorErrorCode(selector));
        if ((access & 0x80) == 0) throw new Cpu80386FaultException(11, "Segment kodu nie jest obecny.", SelectorErrorCode(selector));

        var cpl = CurrentPrivilegeLevel;
        var dpl = (byte)((access >> 5) & 3);
        var rpl = (byte)(selector & 3);
        var conforming = (type & 4) != 0;
        if (conforming ? dpl > cpl : dpl != cpl || rpl > cpl)
            throw new Cpu80386FaultException(13, "Naruszenie poziomu uprzywilejowania kodu.", SelectorErrorCode(selector));
        if (targetOffset > cache.Limit)
            throw new Cpu80386FaultException(13, "Cel skoku przekracza limit segmentu kodu.", SelectorErrorCode(selector));
        if ((type & 1) == 0)
        {
            access |= 1;
            SystemLinearBus.Write(address + 5, access);
        }
        var currentSelector = (ushort)((selector & 0xFFFC) | cpl);
        State.CS = currentSelector;
        State.CsCache = cache with { Selector = currentSelector, AccessRights = access };
        State.ProtectedModeEntryCplZero = false;
    }
}
