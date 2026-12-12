namespace WpfApp4.Emu.Devices.Nes;

public static class NesMapperFactory
{
    private const int K8 = 8 * 1024;
    private const int K16 = 16 * 1024;
    private const int K32 = 32 * 1024;
    private const int K48 = 48 * 1024;

    public static INesMapper Create(NesCartridge cartridge)
    {
        bool banked = cartridge.PrgRom.Length > 0 && cartridge.PrgRom.Length % K8 == 0 && cartridge.ChrRom.Length % K8 == 0;
        switch (cartridge.Mapper)
        {
            case 0:
                Require(cartridge, cartridge.PrgRom.Length is K16 or K32 or K48 && cartridge.ChrRom.Length is 0 or K8);
                return new NromMapper(cartridge);
            case 2:
                Require(cartridge, cartridge.PrgRom.Length > 0 && cartridge.PrgRom.Length % K16 == 0 && cartridge.ChrRom.Length is 0 or K8);
                return new UxromMapper(cartridge);
            case 3:
                Require(cartridge, cartridge.PrgRom.Length is K16 or K32 && cartridge.ChrRom.Length > 0 && cartridge.ChrRom.Length % K8 == 0);
                return new CnromMapper(cartridge);
            case 7:
                Require(cartridge, (cartridge.PrgRom.Length == K16 || (cartridge.PrgRom.Length > 0 && cartridge.PrgRom.Length % K32 == 0))
                    && cartridge.ChrRom.Length is 0 or K8);
                return new AxromMapper(cartridge);
            case 1:
                Require(cartridge, banked);
                return new Mmc1Mapper(cartridge);
            case 4:
                Require(cartridge, banked);
                return new Mmc3Mapper(cartridge);
            case 5:
                Require(cartridge, banked);
                return new Mmc5Mapper(cartridge);
            case 9 or 10:
                Require(cartridge, banked);
                return new Mmc2Mapper(cartridge);
            case 11:
                Require(cartridge, banked);
                return new ColorDreamsMapper(cartridge);
            case 19:
                Require(cartridge, banked);
                return new Namco163Mapper(cartridge);
            case 21 or 22 or 23 or 25:
                Require(cartridge, banked);
                return new Vrc4Mapper(cartridge);
            case 24 or 26:
                Require(cartridge, banked);
                return new Vrc6Mapper(cartridge);
            case 28:
                Require(cartridge, banked);
                return new Action53Mapper(cartridge);
            case 34:
                Require(cartridge, banked);
                return new Mapper34(cartridge);
            case 69:
                Require(cartridge, banked);
                return new Fme7Mapper(cartridge);
            case 85:
                Require(cartridge, banked);
                return new Vrc7Mapper(cartridge);
            default:
                throw new NotSupportedException($"NES mapper {cartridge.Mapper} is not supported.");
        }
    }

    private static void Require(NesCartridge cartridge, bool sizesFit)
    {
        if (!sizesFit)
        {
            throw new InvalidDataException(
                $"NES mapper {cartridge.Mapper}: unsupported PRG-ROM size {cartridge.PrgRom.Length} or CHR-ROM size {cartridge.ChrRom.Length}.");
        }
    }
}

/// <summary>
/// NROM (mapper 0): PRG-ROM 16 or 32 KiB (16 KiB is mirrored at $C000), optional PRG-RAM at $6000-$7FFF,
/// 8 KiB CHR-ROM or CHR-RAM, nametable mirroring from the header.
/// A 48 KiB image is the oversize "NROM-368" board (nesdev wiki "NROM-368"): PRG fills $4800-$FFFF and there is no PRG-RAM.
/// </summary>
// perf-reviewed 2026-12-11: PRG-RAM uses a mask instead of modulo when the size is a power of two (one integer division less per
// $6000-$7FFF access). Not measured: NesPerformanceBenchmarkTests does not touch $6000-$7FFF.
internal sealed class NromMapper : INesMapper
{
    private const int ChrRamSize = 8 * 1024;

    private readonly byte[] _prg;
    private readonly byte[] _chr;
    private readonly byte[] _prgRam;
    private readonly int _prgRamMask; // size - 1 for a power-of-two size, -1 otherwise (modulo)
    private readonly bool _chrIsRam;
    private readonly bool _battery;
    private readonly bool _oversize; // NROM-368
    private bool _batteryDirty;
    // Nametable RAM: 4 KiB so four-screen works; other modes use the pages in _ntBase.
    private readonly byte[] _nametable = new byte[4 * 1024];
    private readonly int[] _ntBase = new int[4];

    internal NromMapper(NesCartridge cartridge)
    {
        _prg = cartridge.PrgRom;
        _chrIsRam = cartridge.ChrRom.Length == 0;
        _chr = _chrIsRam ? new byte[ChrRamSize] : cartridge.ChrRom;
        // iNES 1.0 rule (nesdev "INES"): byte 8 = 0 means 8 KiB PRG-RAM, which NROM boards do not have in reality.
        _oversize = _prg.Length == 48 * 1024;
        _prgRam = new byte[_oversize ? 0 : cartridge.MapperRamSize];
        _prgRamMask = System.Numerics.BitOperations.IsPow2(_prgRam.Length) ? _prgRam.Length - 1 : -1;
        _battery = cartridge.HasBatteryRam;

        for (int table = 0; table < 4; table++)
        {
            int page = cartridge.Mirroring switch
            {
                NesMirroring.Horizontal => table >> 1,
                NesMirroring.Vertical => table & 1,
                NesMirroring.SingleScreenLow => 0,
                NesMirroring.SingleScreenHigh => 1,
                _ => table
            };
            _ntBase[table] = page << 10;
        }
    }

    public bool CpuRead(ushort address, out byte value)
    {
        if (_oversize && address >= 0x4800)
        {
            value = _prg[address - 0x4000];
            return true;
        }

        if (address < 0x6000)
        {
            value = 0;
            return false;
        }

        if (address < 0x8000)
        {
            if (_prgRam.Length == 0)
            {
                value = 0;
                return false;
            }

            value = _prgRam[PrgRamIndex(address)];
            return true;
        }

        // PRG is 16 or 32 KiB, so a mask mirrors the 16 KiB bank at $C000.
        value = _prg[(address - 0x8000) & (_prg.Length - 1)];
        return true;
    }

    // perf-reviewed 2026-12-11: one OR on PRG-RAM write, no per-cycle cost; not measured, path not in NesPerformanceBenchmarkTests
    public void CpuWrite(ushort address, byte value)
    {
        if (address >= 0x6000 && address < 0x8000 && _prgRam.Length > 0)
        {
            _prgRam[PrgRamIndex(address)] = value;
            _batteryDirty |= _battery; // one OR on a PRG-RAM write; false without a battery
        }
    }

    public byte PpuRead(ushort address)
    {
        if (address < 0x2000)
        {
            return _chr[address & (_chr.Length - 1)];
        }

        return _nametable[NametableIndex(address)];
    }

    public void PpuWrite(ushort address, byte value)
    {
        if (address < 0x2000)
        {
            if (_chrIsRam)
            {
                _chr[address & (_chr.Length - 1)] = value;
            }

            return;
        }

        _nametable[NametableIndex(address)] = value;
    }

    public byte[]? BatteryRam => _battery && _prgRam.Length > 0 ? _prgRam : null;

    public bool BatteryDirty => _batteryDirty;

    public void ClearBatteryDirty() => _batteryDirty = false;

    public byte[] CaptureState()
    {
        var state = new byte[StateLength];
        Span<byte> dst = state;
        _prgRam.AsSpan().CopyTo(dst);
        dst = dst[_prgRam.Length..];
        if (_chrIsRam)
        {
            _chr.AsSpan().CopyTo(dst);
            dst = dst[_chr.Length..];
        }

        _nametable.AsSpan().CopyTo(dst);
        return state;
    }

    public void RestoreState(byte[] state)
    {
        if (state.Length != StateLength)
        {
            throw new ArgumentException("NROM state has the wrong size.", nameof(state));
        }

        ReadOnlySpan<byte> src = state;
        src[.._prgRam.Length].CopyTo(_prgRam);
        src = src[_prgRam.Length..];
        if (_chrIsRam)
        {
            src[.._chr.Length].CopyTo(_chr);
            src = src[_chr.Length..];
        }

        src.CopyTo(_nametable);
    }

    private int StateLength => _prgRam.Length + (_chrIsRam ? _chr.Length : 0) + _nametable.Length;

    // Address $2000-$3FFF (mirrors above $3000 fold onto the same tables).
    private int NametableIndex(ushort address) => _ntBase[(address >> 10) & 3] | (address & 0x3FF);

    private int PrgRamIndex(ushort address)
    {
        int offset = address - 0x6000;
        return _prgRamMask >= 0 ? offset & _prgRamMask : offset % _prgRam.Length;
    }
}
