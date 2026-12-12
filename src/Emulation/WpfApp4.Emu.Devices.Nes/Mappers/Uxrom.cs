using System.Numerics;

namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// UxROM (mapper 2), nesdev wiki "UxROM": the 16 KiB bank at $8000-$BFFF is switched by a register written anywhere in
/// $8000-$FFFF; $C000-$FFFF shows the last bank. Bank numbers wrap modulo the bank count. CHR-RAM when there is no CHR-ROM.
/// Bus conflicts (nesdev "Bus conflict", "NES 2.0 submappers"): the written value is ANDed with the ROM byte at the write
/// address only for NES 2.0 submapper 2. Submapper 0 (unspecified) and 1 (no conflicts) write the value as is, so unspecified
/// means permissive: software for boards without conflicts (ANROM and AMROM carts, most iNES 1.0 dumps) works.
/// PRG-RAM at $6000-$7FFF only when the header declares it; otherwise $6000-$7FFF is open bus.
/// </summary>
// perf-reviewed 2026-12-11: CpuRead/CpuWrite are one array index and a mask, the same shape as NROM; 0 B allocation by construction.
// Not measured on a UxROM image (NesPerformanceBenchmarkTests covers NROM only).
internal sealed class UxromMapper : INesMapper
{
    private const int BankSize = 16 * 1024;
    private const int ChrRamSize = 8 * 1024;

    private readonly byte[] _prg;
    private readonly byte[] _chr;
    private readonly byte[] _prgRam;
    private readonly int _prgRamMask; // size - 1 for a power-of-two size, -1 otherwise (modulo)
    private readonly bool _chrIsRam;
    private readonly bool _battery;
    private readonly bool _busConflicts;
    private readonly int _banks;
    private readonly int _lastBankBase;
    private bool _batteryDirty;
    private readonly NametableRam _nametables;
    private byte _register;
    private int _bankBase;

    internal UxromMapper(NesCartridge cartridge)
    {
        _prg = cartridge.PrgRom;
        _chrIsRam = cartridge.ChrRom.Length == 0;
        _chr = _chrIsRam ? new byte[ChrRamSize] : cartridge.ChrRom;
        // iNES 1.0 rule (nesdev "INES"): byte 8 = 0 means 8 KiB PRG-RAM. Real UxROM boards have none; the allocation
        // exists because ppu_read_buffer (blargg) reports through $6000 on this header.
        _prgRam = new byte[cartridge.MapperRamSize];
        _prgRamMask = BitOperations.IsPow2(_prgRam.Length) ? _prgRam.Length - 1 : -1;
        _battery = cartridge.HasBatteryRam;
        _busConflicts = cartridge.Submapper == 2;
        _banks = _prg.Length / BankSize;
        _lastBankBase = (_banks - 1) * BankSize;
        _nametables = new NametableRam(cartridge.Mirroring);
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

        value = _prg[PrgIndex(address)];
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
            value &= _prg[PrgIndex(address)];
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
            throw new ArgumentException("UxROM state has the wrong size.", nameof(state));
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
        _bankBase = (value % _banks) * BankSize;
    }

    private int PrgIndex(ushort address) => address < 0xC000
        ? _bankBase + (address & 0x3FFF)
        : _lastBankBase + (address & 0x3FFF);

    private int PrgRamIndex(ushort address)
    {
        int offset = address - 0x6000;
        return _prgRamMask >= 0 ? offset & _prgRamMask : offset % _prgRam.Length;
    }
}
