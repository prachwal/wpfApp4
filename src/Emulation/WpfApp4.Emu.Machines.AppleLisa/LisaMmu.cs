using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.AppleLisa;

public readonly record struct LisaSegment(ushort Sor, ushort Slr);
public readonly record struct LisaTranslation(bool Valid, uint PhysicalAddress, bool BusError);
public sealed record LisaMmuSnapshot(ushort[] Sor, ushort[] Slr, bool Setup, byte Segment1Context, byte Segment2Context);

/// <summary>Lisa segmented MMU: four contexts, 128 128-KiB segments per context.</summary>
public sealed class LisaMmu
{
    private readonly ushort[,] _sor = new ushort[4, 128];
    private readonly ushort[,] _slr = new ushort[4, 128];
    public bool Setup { get; private set; } = true;
    public byte Segment1Context { get; private set; }
    public byte Segment2Context { get; private set; }

    public LisaSegment GetSegment(int context, int segment) => new(_sor[context, segment], _slr[context, segment]);
    public void SetSegment(int context, int segment, ushort sor, ushort slr)
    {
        if ((uint)context >= 4) throw new ArgumentOutOfRangeException(nameof(context));
        if ((uint)segment >= 128) throw new ArgumentOutOfRangeException(nameof(segment));
        _sor[context, segment] = sor;
        _slr[context, segment] = slr;
    }

    public LisaMmuSnapshot Capture()
    {
        ushort[] sor = new ushort[512], slr = new ushort[512];
        for (int c = 0, i = 0; c < 4; c++)
            for (int s = 0; s < 128; s++, i++) { sor[i] = _sor[c, s]; slr[i] = _slr[c, s]; }
        return new(sor, slr, Setup, Segment1Context, Segment2Context);
    }
    public void Restore(LisaMmuSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Sor.Length != 512 || snapshot.Slr.Length != 512 || snapshot.Segment1Context > 3 || snapshot.Segment2Context > 3)
            throw new ArgumentException("Invalid Lisa MMU snapshot.", nameof(snapshot));
        for (int c = 0, i = 0; c < 4; c++)
            for (int s = 0; s < 128; s++, i++) { _sor[c, s] = snapshot.Sor[i]; _slr[c, s] = snapshot.Slr[i]; }
        Setup = snapshot.Setup; Segment1Context = snapshot.Segment1Context; Segment2Context = snapshot.Segment2Context;
    }

    public void SetSetup(bool enabled) => Setup = enabled;
    public void SetSegment1Context(byte value) => Segment1Context = (byte)(value & 3);
    public void SetSegment2Context(byte value) => Segment2Context = (byte)(value & 3);

    public LisaTranslation Translate(uint logicalAddress, M68kFunctionCode functionCode, bool write)
    {
        logicalAddress &= 0x00FF_FFFF;
        if ((logicalAddress & 0x4000) == 0) return new(false, 0, false); // special space is decoded by the bus
        int context = Setup ? 0 : functionCode switch
        {
            M68kFunctionCode.SupervisorData or M68kFunctionCode.SupervisorProgram => 0,
            M68kFunctionCode.UserProgram => Segment1Context,
            M68kFunctionCode.UserData => Segment2Context,
            _ => 0
        };
        int segment = (int)(logicalAddress >> 17) & 0x7F;
        uint offset = logicalAddress & 0x1_FFFF;
        ushort slr = _slr[context, segment];
        int type = slr >> 12;
        int limit = slr & 0xFF;
        bool stack = type is 4 or 6;
        bool readOnly = type is 4 or 5;
        if (type is not (4 or 5 or 6 or 7 or 9 or 15)) return new(false, 0, true);
        bool withinLimit = stack ? offset >= (uint)((0xFF - limit) << 9) : offset < (uint)((0x100 - limit) << 9);
        if (!withinLimit || (write && readOnly)) return new(false, 0, true);
        uint physical = (((uint)_sor[context, segment] & 0x0FFF) << 9) + offset;
        return new(true, physical & 0x001F_FFFF, false);
    }

    internal ushort ReadControl(uint address) => address switch
    {
        0xE008 => Segment1Context,
        0xE00C => Segment2Context,
        0xE010 => Setup ? (ushort)1 : (ushort)0,
        _ => 0xFFFF
    };
    internal void WriteControl(uint address, ushort value)
    {
        switch (address)
        {
            case 0xE00A: Segment1Context = (byte)(value & 3); break;
            case 0xE00E: Segment2Context = (byte)(value & 3); break;
            case 0xE012: Setup = (value & 1) != 0; break;
        }
    }

    public void Reset()
    {
        Array.Clear(_sor); Array.Clear(_slr);
        Setup = true; Segment1Context = Segment2Context = 0;
    }
}
