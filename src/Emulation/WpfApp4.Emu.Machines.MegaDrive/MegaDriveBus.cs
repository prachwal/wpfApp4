using WpfApp4.Emu.Devices.TexasInstruments;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.MegaDrive;

public sealed record MegaDriveBusSnapshot(byte[] WorkRam, byte[] Sram, uint SramStart, uint SramEnd,
    byte Region, bool Z80BusRequest, bool Z80BusGranted, bool Z80ResetReleased, ushort BankShift, byte BankBits,
    byte Port1Data, byte Port1Control, byte Port2Data, byte Port2Control, byte InterruptLevel, long PendingStalls,
    byte[]? PageRegisters = null);

/// <summary>24-bit Mega Drive main bus. Cartridge and work RAM are decoded before hardware mirrors and MMIO.</summary>
public sealed class MegaDriveBus : IM68kBus, ICpuStallSource
{
    public const uint CartridgeEnd = 0x400000;
    /// <summary>Largest image accepted. Above <see cref="CartridgeEnd"/> the SSF2 bank registers select what the cartridge window shows.</summary>
    public const uint MaxCartridgeLength = 0x800000;
    private const int PageShift = 19; // 512 KiB pages
    public const uint Z80Start = 0xA00000;
    public const uint IoStart = 0xA10000;
    public const uint BusRequestAddress = 0xA11100;
    public const uint ResetAddress = 0xA11200;
    public const uint VdpStart = 0xC00000;
    public const uint WorkRamStart = 0xE00000;
    public const int WorkRamLength = 0x10000;
    private readonly byte[] _workRam = new byte[WorkRamLength];
    private byte[] _cartridge = [];
    private byte[]? _fullImage; // only for images over 4 MiB: _cartridge is then the window the CPU sees
    private byte[] _sram = [];
    private readonly byte[] _pageRegisters = [0, 1, 2, 3, 4, 5, 6, 7];
    private uint _sramStart, _sramEnd;
    private byte _region;
    private bool _z80BusRequest, _z80BusGranted, _z80ResetReleased;
    private ushort _bankShift;
    private byte _bankBits;
    private byte _port1Data = 0x7F, _port1Control, _port2Data = 0x7F, _port2Control;
    private byte _interruptLevel;
    private long _stallCycles;

    public MegaDriveBus(MegaDriveVdp vdp, Sn76489Psg psg, MegaDriveProfile profile)
    {
        Vdp = vdp ?? throw new ArgumentNullException(nameof(vdp));
        Psg = psg ?? throw new ArgumentNullException(nameof(psg));
        Profile = profile ?? throw new ArgumentNullException(nameof(profile));
        Vdp.SetDmaRead(address => ReadWordBigEndian(address, M68kFunctionCode.SupervisorData));
    }

    public MegaDriveVdp Vdp { get; }
    public Sn76489Psg Psg { get; }
    public MegaDriveProfile Profile { get; private set; }
    public bool HasCartridge => _cartridge.Length != 0;
    public ReadOnlyMemory<byte> Cartridge => _cartridge;
    public byte[] WorkRam => _workRam;
    public int InterruptLevel => _interruptLevel;
    public bool Z80BusRequest => _z80BusRequest;
    public bool Z80BusGranted => _z80BusGranted;
    public bool Z80ResetReleased => _z80ResetReleased;
    public uint Z80BankAddress => (uint)(_bankShift & 0x1FF) << 15;
    public MegaDriveGamepad Port1 { get; } = new();
    public MegaDriveGamepad Port2 { get; } = new();
    public Func<uint, byte>? Z80MemoryRead { get; set; }
    public Action<uint, byte>? Z80MemoryWrite { get; set; }

    public void SetProfile(MegaDriveProfile profile) => Profile = profile ?? throw new ArgumentNullException(nameof(profile));

    public void InsertCartridge(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length < 8 || (uint)image.Length > MaxCartridgeLength) throw new ArgumentException("Cartridge image must be between 8 bytes and 8 MiB.", nameof(image));
        _fullImage = image.Length > CartridgeEnd ? (byte[])image.Clone() : null;
        _cartridge = _fullImage is null ? (byte[])image.Clone() : new byte[CartridgeEnd];
        _sram = [];
        _sramStart = _sramEnd = 0;
        ResetPageRegisters();
        SramDirty = false;
        if (TryReadSramRange(image, out uint start, out uint end))
        {
            _sramStart = start; _sramEnd = end;
            _sram = new byte[checked((int)(end - start + 1))];
        }
        _region = ParseRegion(image);
    }

    public void EjectCartridge()
    { _cartridge = []; _fullImage = null; _sram = []; _sramStart = _sramEnd = 0; _region = 0; SramDirty = false; }

    public MegaDriveBusSnapshot Capture() => new((byte[])_workRam.Clone(), (byte[])_sram.Clone(), _sramStart, _sramEnd,
        _region, _z80BusRequest, _z80BusGranted, _z80ResetReleased, _bankShift, _bankBits,
        _port1Data, _port1Control, _port2Data, _port2Control, _interruptLevel, _stallCycles,
        (byte[])_pageRegisters.Clone());

    public void Restore(MegaDriveBusSnapshot s)
    {
        if (s.WorkRam.Length != WorkRamLength) throw new ArgumentException("Invalid work RAM snapshot.", nameof(s));
        if (s.Sram.Length != _sram.Length) throw new ArgumentException("Snapshot cartridge SRAM does not match the mounted cartridge.", nameof(s));
        s.WorkRam.CopyTo(_workRam, 0); s.Sram.CopyTo(_sram, 0); SramDirty = _sram.Length != 0; _sramStart=s.SramStart; _sramEnd=s.SramEnd; _region=s.Region;
        _z80BusRequest=s.Z80BusRequest; _z80BusGranted=s.Z80BusGranted; _z80ResetReleased=s.Z80ResetReleased;
        _bankShift=s.BankShift; _bankBits=s.BankBits; _port1Data=s.Port1Data; _port1Control=s.Port1Control;
        _port2Data=s.Port2Data; _port2Control=s.Port2Control; _interruptLevel=s.InterruptLevel; _stallCycles=s.PendingStalls;
        if (s.PageRegisters is { Length: 8 }) { s.PageRegisters.CopyTo(_pageRegisters, 0); MapAllWindows(); } else ResetPageRegisters();
    }

    public void Reset()
    {
        Array.Clear(_workRam); _z80BusRequest = false; _z80BusGranted = false; _z80ResetReleased = false;
        _bankShift = 0; _bankBits = 0; _port1Data = _port2Data = 0x7F; _port1Control = _port2Control = 0;
        ResetPageRegisters();
        _interruptLevel = 0; _stallCycles = 0; Port1.Restore(new(0, 0, true, 0)); Port2.Restore(new(0, 0, true, 0));
    }

    public void SetInterruptLevel(int level) => _interruptLevel = (byte)Math.Clamp(level, 0, 7);

    public byte Read(uint address) => ReadByte(address & 0x00FF_FFFF, M68kFunctionCode.UserData);
    public void Write(uint address, byte value) => WriteByte(address & 0x00FF_FFFF, value, M68kFunctionCode.UserData);

    public byte ReadByte(uint address, M68kFunctionCode functionCode)
    {
        address &= 0x00FF_FFFF;
        if (address < CartridgeEnd) return ReadCartridge(address);
        if (address is >= Z80Start and < 0xA10000) return ReadZ80Window(address);
        if (address is >= IoStart and < 0xA10020) return ReadIo(address);
        if (address is >= VdpStart and < 0xC00020) return ReadVdpByte(address);
        if (address >= WorkRamStart) return _workRam[address & 0xFFFF];
        return 0xFF;
    }

    public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
    {
        address &= 0x00FF_FFFF;
        if (address < CartridgeEnd) { WriteSram(address, value); return; }
        if (address is >= Z80Start and < 0xA10000) { WriteZ80Window(address, value); return; }
        if (address is >= IoStart and < 0xA10020) { WriteIo(address, value); return; }
        if (address == BusRequestAddress || address == BusRequestAddress + 1)
        { WriteBusRequest((address & 1) == 0 ? (ushort)(value << 8) : value); return; }
        if (address == ResetAddress || address == ResetAddress + 1)
        { WriteReset((address & 1) == 0 ? (ushort)(value << 8) : value); return; }
        if (address is >= VdpStart and < 0xC00020)
        {
            if ((address & 0x1F) == 0x11) Psg.Write(value); else Vdp.WriteByte(address - VdpStart, value);
            return;
        }
        if (address >= WorkRamStart) { _workRam[address & 0xFFFF] = value; return; }
        // Last, so the hot VDP and work RAM writes do not pay for the mapper check.
        if (address is >= 0xA130F3 and <= 0xA130FF && (address & 1) != 0) WritePageRegister(address, value);
    }

    public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode)
    {
        if ((address & 1) != 0) { _stallCycles += 50; return 0xFFFF; }
        return (ushort)((ReadByte(address, functionCode) << 8) | ReadByte(address + 1, functionCode));
    }

    public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
    {
        if ((address & 1) != 0) { _stallCycles += 50; return; }
        if (address == BusRequestAddress) { WriteBusRequest(value); return; }
        if (address == ResetAddress) { WriteReset(value); return; }
        uint aligned = address & 0x00FF_FFFF;
        if (aligned is >= VdpStart and < 0xC00020)
        {
            if ((aligned & 0x1F) == 0x10 || (aligned & 0x1F) == 0x12) Psg.Write((byte)value);
            else Vdp.WriteWord(aligned - VdpStart, value);
            return;
        }
        WriteByte(aligned, (byte)(value >> 8), functionCode);
        WriteByte(aligned + 1, (byte)value, functionCode);
    }

    public byte AcknowledgeInterrupt(int level)
    {
        if (Vdp.InterruptLevel == level) _ = Vdp.AcknowledgeInterrupt(level);
        RefreshInterrupts();
        return level == 6 ? (byte)30 : level == 4 ? (byte)28 : (byte)0xFF;
    }

    public void RefreshInterrupts() => _interruptLevel = (byte)Vdp.InterruptLevel;

    public void AdvanceZ80BusState()
    {
        if (_z80BusRequest) _z80BusGranted = true;
        else _z80BusGranted = false;
    }

    /// <summary>Reads the Z80 address space, including its 32 KiB banked 68k cartridge window.</summary>
    public byte ReadZ80Memory(ushort address)
    {
        if (address >= 0x8000)
            return _cartridge.Length == 0 ? (byte)0xFF : _cartridge[(_bankShift * 0x8000u + (uint)(address - 0x8000)) % (uint)_cartridge.Length];
        return Z80MemoryRead?.Invoke(address) ?? 0xFF;
    }

    /// <summary>Writes Z80 RAM/register space; bank selection shifts one low bit per write to $6000-$60FF.</summary>
    public void WriteZ80Memory(ushort address, byte value)
    {
        if (address is >= 0x6000 and < 0x6100)
        {
            _bankShift = (ushort)(((_bankShift >> 1) | ((value & 1) << 8)) & 0x1FF);
            if (_bankBits < 9) _bankBits++;
            return;
        }
        if (address < 0x8000) Z80MemoryWrite?.Invoke(address, value);
    }

    public long TakeStallCycles(long cpuCycles) { long result = _stallCycles; _stallCycles = 0; return result; }
    public void QueueDmaStallCycles(int cycles) { if (cycles > 0) _stallCycles += cycles; }

    private byte ReadCartridge(uint address)
    {
        if (_sram.Length != 0 && address >= _sramStart && address <= _sramEnd) return _sram[(address - _sramStart) % (uint)_sram.Length];
        return _cartridge.Length == 0 ? (byte)0xFF : _cartridge[address % (uint)_cartridge.Length];
    }

    private void ResetPageRegisters()
    {
        for (int window = 0; window < 8; window++) _pageRegisters[window] = (byte)window;
        MapAllWindows();
    }

    // $A130F3 is window 1 ... $A130FF is window 7. Only cartridges over 4 MiB have the mapper; elsewhere the write is ignored.
    private void WritePageRegister(uint address, byte value)
    {
        if (_fullImage is null) return;
        int window = (int)((address - 0xA130F1) >> 1);
        _pageRegisters[window] = (byte)(value & 0x3F);
        MapWindow(window);
    }

    // perf-reviewed 2026-12-09: the banked image is copied into the 4 MiB window when a register changes, so ReadCartridge and
    // the Z80 bank window stay the plain array reads they were. ReleaseClockBenchmark, 3 interleaved rounds of best-of-5, ms per 25,000
    // cycles: before 2.10/2.55/2.20, after 2.15/2.09/2.12 (noise). A per-read branch in ReadCartridge measured about 3% slower, so it is not used.
    private void MapAllWindows()
    { for (int window = 0; window < 8; window++) MapWindow(window); }

    private void MapWindow(int window)
    {
        if (_fullImage is null) return;
        int destination = window << PageShift;
        int source = _pageRegisters[window] << PageShift;
        int available = Math.Clamp(_fullImage.Length - source, 0, 1 << PageShift);
        if (available > 0) Buffer.BlockCopy(_fullImage, source, _cartridge, destination, available);
        if (available < 1 << PageShift) Array.Fill(_cartridge, (byte)0xFF, destination + available, (1 << PageShift) - available);
    }

    private void WriteSram(uint address, byte value)
    { if (_sram.Length != 0 && address >= _sramStart && address <= _sramEnd) { _sram[(address - _sramStart) % (uint)_sram.Length] = value; SramDirty = true; } }

    private byte ReadZ80Window(uint address)
    {
        if (!_z80BusGranted || !_z80ResetReleased) return 0xFF;
        return ReadZ80Memory((ushort)(address - Z80Start));
    }

    private void WriteZ80Window(uint address, byte value)
    { if (_z80BusGranted && _z80ResetReleased) WriteZ80Memory((ushort)(address - Z80Start), value); }

    private byte ReadIo(uint address) => (address & 0x1F) switch
    {
        0x01 => _region,
        0x03 => ReadPort(Port1, _port1Data, _port1Control),
        0x05 => ReadPort(Port2, _port2Data, _port2Control),
        0x09 => Port1.ReadControl(),
        0x0B => Port2.ReadControl(),
        _ => 0xFF
    };

    private void WriteIo(uint address, byte value)
    {
        switch (address & 0x1F)
        {
            case 0x03: _port1Data = value; Port1.WriteData(value); break;
            case 0x05: _port2Data = value; Port2.WriteData(value); break;
            case 0x09: _port1Control = value; Port1.Control = value; break;
            case 0x0B: _port2Control = value; Port2.Control = value; break;
        }
    }

    private static byte ReadPort(MegaDriveGamepad pad, byte data, byte control)
    {
        byte padBits = pad.ReadData();
        return (byte)((data & control) | (padBits & ~control));
    }

    private byte ReadVdpByte(uint address)
    {
        if ((address & 0x1F) == 0x11) return 0xFF;
        return Vdp.ReadByte(address - VdpStart);
    }

    private void WriteBusRequest(ushort value)
    { _z80BusRequest = (value & 0x0100) != 0 || (value & 1) != 0; if (!_z80BusRequest) _z80BusGranted = false; }
    private void WriteReset(ushort value)
    { _z80ResetReleased = (value & 0x0100) != 0 || (value & 1) != 0; }

    private static uint ReadRomLong(byte[] image, int address) => ((uint)image[address] << 24) | ((uint)image[address + 1] << 16) | ((uint)image[address + 2] << 8) | image[address + 3];

    private static bool TryReadSramRange(byte[] image, out uint start, out uint end)
    {
        start = end = 0;
        if (image.Length < 0x1BC || image[0x1B0] != (byte)'R' || image[0x1B1] != (byte)'A') return false;
        start = ReadRomLong(image, 0x1B4); end = ReadRomLong(image, 0x1B8);
        return start <= end && end < 0x1000000 && (start & 1) == 0;
    }

    /// <summary>Bytes of battery SRAM the header of <paramref name="image"/> declares, or 0 when it has none.</summary>
    public static int SramLength(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return TryReadSramRange(image, out uint start, out uint end) ? checked((int)(end - start + 1)) : 0;
    }

    /// <summary>True when SRAM changed since it was loaded, last cleared or inserted.</summary>
    public bool SramDirty { get; private set; }
    public bool HasSram => _sram.Length != 0;
    public byte[] ReadSram() => (byte[])_sram.Clone();
    public void MarkSramClean() => SramDirty = false;

    /// <summary>Loads saved SRAM; false (nothing changed) when its size is not that of the inserted cartridge.</summary>
    public bool LoadSram(ReadOnlySpan<byte> data, bool markDirty = false)
    {
        if (_sram.Length == 0 || data.Length != _sram.Length) return false;
        data.CopyTo(_sram);
        SramDirty = markDirty;
        return true;
    }

    private static byte ParseRegion(byte[] image)
    {
        if (image.Length < 0x200) return 0xA0;
        ReadOnlySpan<byte> region = image.AsSpan(0x1F0, 16);
        byte value = 0;
        foreach (byte c in region)
        {
            if (c is (byte)'U' or (byte)'u') value |= 0xA0;
            if (c is (byte)'J' or (byte)'j') value |= 0x20;
            if (c is (byte)'E' or (byte)'e') value |= 0xA0;
        }
        return value == 0 ? (byte)0xA0 : value;
    }
}
