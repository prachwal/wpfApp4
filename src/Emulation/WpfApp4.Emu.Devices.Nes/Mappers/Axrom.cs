using System.Numerics;

namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// AxROM (mapper 7), nesdev wiki "AxROM": a register in $8000-$FFFF selects a 32 KiB PRG bank (bits 0-2) and the single-screen
/// nametable page (bit 4: 0 = low, 1 = high). CHR-RAM 8 KiB when there is no CHR-ROM. Bank numbers wrap modulo the bank count.
/// Bus conflicts (nesdev "Bus conflict", "NES 2.0 submappers"): the written value is ANDed with the ROM byte at the write
/// address only for NES 2.0 submapper 2. Submapper 0 (unspecified) and 1 (no conflicts) write the value as is, so unspecified
/// means permissive (ANROM and AMROM carts, most iNES 1.0 mapper-7 dumps). The header's mirroring is ignored: AxROM is always
/// single-screen. PRG-RAM at $6000-$7FFF only when the header declares it; otherwise open bus.
/// </summary>
// perf-reviewed 2026-12-11: CpuRead/CpuWrite are one array index and a mask, the same shape as NROM; 0 B allocation by construction.
// Not measured on an AxROM image (NesPerformanceBenchmarkTests covers NROM only).
internal sealed class AxromMapper : INesMapper
{
    private const int PrgBankSize = 32 * 1024;
    private const int ChrRamSize = 8 * 1024;

    private readonly byte[] _prg;
    private readonly byte[] _chr;
    private readonly byte[] _prgRam;
    private readonly int _prgRamMask; // size - 1 for a power-of-two size, -1 otherwise (modulo)
    private readonly bool _chrIsRam;
    private readonly bool _battery;
    private readonly bool _busConflicts;
    private readonly int _banks;
    private readonly NametableRam _nametables = new(NesMirroring.SingleScreenLow);
    private byte _register;
    private int _bankBase;
    private bool _batteryDirty;

    internal AxromMapper(NesCartridge cartridge)
    {
        // A 16 KiB image (seen in homebrew dumps) is mirrored into the 32 KiB window.
        _prg = cartridge.PrgRom.Length == PrgBankSize / 2 ? [.. cartridge.PrgRom, .. cartridge.PrgRom] : cartridge.PrgRom;
        _chrIsRam = cartridge.ChrRom.Length == 0;
        _chr = _chrIsRam ? new byte[ChrRamSize] : cartridge.ChrRom;
        // iNES 1.0 rule (nesdev "INES"): byte 8 = 0 means 8 KiB PRG-RAM. Real AxROM boards have none; the allocation
        // exists because the iNES 1.0 rule says so.
        _prgRam = new byte[cartridge.MapperRamSize];
        _prgRamMask = BitOperations.IsPow2(_prgRam.Length) ? _prgRam.Length - 1 : -1;
        _battery = cartridge.HasBatteryRam;
        _busConflicts = cartridge.Submapper == 2;
        _banks = _prg.Length / PrgBankSize;
    }

    public bool CpuRead(ushort address, out byte value)
    {
        if (address < 0x8000)
        {
            if (address >= 0x6000 && _prgRam.Length > 0)
            {
                value = _prgRam[PrgRamIndex(address)];
                return true;
            }

            value = 0;
            return false;
        }

        value = _prg[_bankBase | (address & 0x7FFF)];
        return true;
    }

    // perf-reviewed 2026-12-11: one OR on PRG-RAM write, no per-cycle cost; not measured, path not in NesPerformanceBenchmarkTests
    public void CpuWrite(ushort address, byte value)
    {
        if (address < 0x8000)
        {
            if (address >= 0x6000 && _prgRam.Length > 0)
            {
                _prgRam[PrgRamIndex(address)] = value;
                _batteryDirty |= _battery; // one OR on a PRG-RAM write; false without a battery
            }

            return;
        }

        if (_busConflicts)
        {
            value &= _prg[_bankBase | (address & 0x7FFF)];
        }

        Select(value);
    }

    public byte PpuRead(ushort address) => address < 0x2000 ? _chr[address] : _nametables.Read(address);

    public void PpuWrite(ushort address, byte value)
    {
        if (address >= 0x2000)
        {
            _nametables.Write(address, value);
        }
        else if (_chrIsRam)
        {
            _chr[address] = value;
        }
    }

    public byte[]? BatteryRam => _battery && _prgRam.Length > 0 ? _prgRam : null;

    public bool BatteryDirty => _batteryDirty;

    public void ClearBatteryDirty() => _batteryDirty = false;

    public byte[] CaptureState()
    {
        var state = new byte[StateLength];
        state[0] = _register;
        Span<byte> rest = state.AsSpan(1);
        _prgRam.AsSpan().CopyTo(rest);
        rest = rest[_prgRam.Length..];
        if (_chrIsRam)
        {
            _chr.AsSpan().CopyTo(rest);
            rest = rest[_chr.Length..];
        }

        _nametables.CopyTo(rest);
        return state;
    }

    public void RestoreState(byte[] state)
    {
        if (state.Length != StateLength)
        {
            throw new ArgumentException("AxROM state has the wrong size.", nameof(state));
        }

        Select(state[0]);
        ReadOnlySpan<byte> rest = state.AsSpan(1);
        rest[.._prgRam.Length].CopyTo(_prgRam);
        rest = rest[_prgRam.Length..];
        if (_chrIsRam)
        {
            rest[.._chr.Length].CopyTo(_chr);
            rest = rest[_chr.Length..];
        }

        _nametables.CopyFrom(rest);
    }

    private int StateLength => 1 + _prgRam.Length + (_chrIsRam ? _chr.Length : 0) + NametableRam.Size;

    private void Select(byte value)
    {
        _register = value;
        _bankBase = (value & 7) % _banks * PrgBankSize;
        _nametables.SetMirroring((value & 0x10) != 0 ? NesMirroring.SingleScreenHigh : NesMirroring.SingleScreenLow);
    }

    private int PrgRamIndex(ushort address)
    {
        int offset = address - 0x6000;
        return _prgRamMask >= 0 ? offset & _prgRamMask : offset % _prgRam.Length;
    }
}
