using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.AppleLisa;

/// <summary>24-bit CPU bus with the Lisa MMU in front of physical RAM and devices.</summary>
public sealed class AppleLisaBus : IM68kBus
{
    public const uint AddressMask = 0x00FF_FFFF;
    public const uint FloppyRamStart = 0x00C000;
    public const uint CopsViaStart = 0x00DD81;
    public const uint ParallelViaStart = 0x00D901;
    public const uint SccStart = 0x00D241;
    private readonly byte[] _rom;
    private readonly byte[] _ram;
    private readonly byte[] _floppyRam = new byte[0x400];
    private readonly Via6522 _cops;
    private readonly Via6522 _parallel;
    private readonly Scc8530 _scc;
    private bool _busError;
    private bool _vblankMask;
    private bool _vblankPending;
    private int _vblankStatusCycles;

    private const int VblankStatusDurationCycles = 458;

    public AppleLisaBus(byte[] rom, int ramBytes, LisaMmu? mmu = null, Via6522? cops = null, Via6522? parallel = null, Scc8530? scc = null)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != 0x4000) throw new ArgumentException("Lisa boot ROM must be 16 KiB.", nameof(rom));
        if (ramBytes is not (512 * 1024 or 1024 * 1024)) throw new ArgumentOutOfRangeException(nameof(ramBytes));
        _rom = rom.ToArray(); _ram = new byte[ramBytes];
        Mmu = mmu ?? new LisaMmu(); _cops = cops ?? new Via6522(); _parallel = parallel ?? new Via6522(); _scc = scc ?? new Scc8530();
        Reset();
    }

    public LisaMmu Mmu { get; }
    public Via6522 CopsVia => _cops;
    public Via6522 ParallelVia => _parallel;
    public Scc8530 Scc => _scc;
    public byte[] Ram => _ram;
    public byte[] FloppyRam => _floppyRam;
    public byte VideoLatch { get; private set; }
    public bool VblankPending => _vblankPending;
    public bool VblankMasked => _vblankMask;
    public int VblankStatusCycles => _vblankStatusCycles;
    public byte Read(uint address) => ReadByte(address & AddressMask, M68kFunctionCode.SupervisorData);
    public void Write(uint address, byte value) => WriteByte(address & AddressMask, value, M68kFunctionCode.SupervisorData);

    public byte ReadByte(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if ((address & 0x4000) == 0)
        {
            if ((address & 0xC000) == 0) return _rom[address & 0x3FFF];
            if (TryReadMmuRegister(address, functionCode, out ushort mmuValue)) return (address & 1) == 0 ? (byte)(mmuValue >> 8) : (byte)mmuValue;
            BusError(); return 0xFF;
        }
        LisaTranslation translation = Mmu.Translate(address, functionCode, write: false);
        if (!translation.Valid) { if (translation.BusError) BusError(); return 0xFF; }
        return ReadPhysical(translation.PhysicalAddress);
    }

    public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if ((address & 0x4000) == 0)
        {
            if (TryReadMmuRegister(address, functionCode, out ushort current))
            {
                ushort next = (address & 1) == 0 ? (ushort)((current & 0x00FF) | (value << 8)) : (ushort)((current & 0xFF00) | value);
                WriteMmuRegister(address, functionCode, next); return;
            }
            BusError(); return;
        }
        LisaTranslation translation = Mmu.Translate(address, functionCode, write: true);
        if (!translation.Valid) { if (translation.BusError) BusError(); return; }
        WritePhysical(translation.PhysicalAddress, value);
    }

    public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if ((address & 1) != 0) { BusError(); return 0xFFFF; }
        if ((address & 0x4000) == 0 && TryReadMmuRegister(address, functionCode, out ushort mmuValue)) return mmuValue;
        return (ushort)((ReadByte(address, functionCode) << 8) | ReadByte((address + 1) & AddressMask, functionCode));
    }

    public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if ((address & 1) != 0) { BusError(); return; }
        if ((address & 0x4000) == 0 && TryReadMmuRegister(address, functionCode, out _)) { WriteMmuRegister(address, functionCode, value); return; }
        WriteByte(address, (byte)(value >> 8), functionCode);
        WriteByte((address + 1) & AddressMask, (byte)value, functionCode);
    }

    public bool ConsumeBusError() { bool pending = _busError; _busError = false; return pending; }
    public byte AcknowledgeInterrupt(int level)
    {
        if (level == 1 && _vblankPending) _vblankPending = false;
        return 0xFF; // Lisa's internal interrupts use 68000 autovectors.
    }
    public void RaiseVblank()
    {
        if (!_vblankMask) return;
        _vblankPending = true;
        _vblankStatusCycles = VblankStatusDurationCycles;
    }
    public void AdvanceVblankStatus(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        _vblankStatusCycles = (int)Math.Max(0, _vblankStatusCycles - cycles);
    }
    public void RestoreControls(byte videoLatch, bool vblankMask, bool vblankPending, int vblankStatusCycles = 0)
    {
        if (vblankStatusCycles is < 0 or > VblankStatusDurationCycles) throw new ArgumentOutOfRangeException(nameof(vblankStatusCycles));
        VideoLatch = videoLatch; _vblankMask = vblankMask; _vblankPending = vblankPending; _vblankStatusCycles = vblankStatusCycles;
    }
    public void Reset() { Array.Clear(_ram); Array.Clear(_floppyRam); Mmu.Reset(); _busError = false; _vblankMask = _vblankPending = false; _vblankStatusCycles = 0; VideoLatch = 0; _cops.Reset(); _parallel.Reset(); _scc.Reset(); }

    private byte ReadPhysical(uint address)
    {
        if (address is >= FloppyRamStart and < 0x00C800)
            return (address & 1) != 0 ? _floppyRam[(address - FloppyRamStart) >> 1] : (byte)0xFF;
        if (address is >= CopsViaStart and <= CopsViaStart + 0x1E && (address & 1) != 0)
            return _cops.Read((address - CopsViaStart) >> 1);
        if (address is >= ParallelViaStart and <= ParallelViaStart + 0x78 && (address & 7) == 1)
            return _parallel.Read((address - ParallelViaStart) >> 3);
        if ((address & 1) != 0 && address is >= SccStart and <= SccStart + 6)
            return address switch
            {
                0x00D241 => _scc.ReadControl(1),
                0x00D243 => _scc.ReadControl(0),
                0x00D245 => _scc.ReadData(1),
                0x00D247 => _scc.ReadData(0),
                _ => 0xFF
            };
        if (address is >= 0xE008 and <= 0xE010 && (address & 1) == 0) return (byte)Mmu.ReadControl(address);
        if (address == 0xE018) return (byte)((_vblankMask ? 1 : 0) | (_vblankPending ? 0x80 : 0));
        if (address == 0xE800) return VideoLatch;
        if (address == 0xF800) return _vblankStatusCycles > 0 && _vblankMask ? (byte)0x04 : (byte)0;
        if (address < _ram.Length) return _ram[address];
        return 0xFF;
    }

    private void WritePhysical(uint address, byte value)
    {
        if (address is >= FloppyRamStart and < 0x00C800)
        { if ((address & 1) != 0) _floppyRam[(address - FloppyRamStart) >> 1] = value; return; }
        if (address is >= CopsViaStart and <= CopsViaStart + 0x1E && (address & 1) != 0)
        { _cops.Write((address - CopsViaStart) >> 1, value); return; }
        if (address is >= ParallelViaStart and <= ParallelViaStart + 0x78 && (address & 7) == 1)
        { _parallel.Write((address - ParallelViaStart) >> 3, value); return; }
        if ((address & 1) != 0 && address is >= SccStart and <= SccStart + 6)
        {
            switch (address)
            {
                case 0x00D241: _scc.WriteControl(1, value); break;
                case 0x00D243: _scc.WriteControl(0, value); break;
                case 0x00D245: _scc.WriteData(1, value); break;
                case 0x00D247: _scc.WriteData(0, value); break;
            }
            return;
        }
        if (address is 0xE00A or 0xE00E or 0xE012) { Mmu.WriteControl(address, value); return; }
        if (address == 0xE018) { _vblankMask = false; return; }
        if (address == 0xE01A) { _vblankMask = true; return; }
        if (address == 0xE800) { VideoLatch = value; return; }
        if (address < _ram.Length) _ram[address] = value;
    }

    private bool TryReadMmuRegister(uint address, M68kFunctionCode fc, out ushort value)
    {
        int context = ContextFor(fc);
        int segment = (int)(address >> 17) & 0x7F;
        uint selector = address & 0x3FFF;
        if ((address & 0xC000) == 0x8000 && selector is 0 or 8)
        {
            LisaSegment descriptor = Mmu.GetSegment(context, segment);
            value = selector == 0 ? descriptor.Slr : descriptor.Sor;
            return true;
        }
        value = 0;
        return false;
    }

    private void WriteMmuRegister(uint address, M68kFunctionCode fc, ushort value)
    {
        int context = ContextFor(fc);
        int segment = (int)(address >> 17) & 0x7F;
        uint selector = address & 0x3FFF;
        LisaSegment current = Mmu.GetSegment(context, segment);
        Mmu.SetSegment(context, segment, selector == 8 ? value : current.Sor, selector == 0 ? value : current.Slr);
    }

    private static int ContextFor(M68kFunctionCode fc) => fc switch
    {
        M68kFunctionCode.UserProgram => 1,
        M68kFunctionCode.UserData => 2,
        _ => 0
    };
    private void BusError() => _busError = true;
}
