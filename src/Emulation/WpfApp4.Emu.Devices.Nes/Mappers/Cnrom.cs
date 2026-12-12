using System.Numerics;

namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// CNROM (mapper 3), nesdev wiki "CNROM": PRG is fixed (16 or 32 KiB, mirrored like NROM); a register written in $8000-$FFFF
/// selects an 8 KiB CHR-ROM bank with the bits the CHR size needs (bits 0-1 for up to 32 KiB). Bank numbers wrap modulo
/// the bank count. Bus conflicts (nesdev "Bus conflict", "NES 2.0 submappers"): the written value is ANDed with the ROM byte
/// at the write address only for NES 2.0 submapper 2. Submapper 0 (unspecified) and 1 (no conflicts) write the value as is,
/// so unspecified means permissive. PRG-RAM at $6000-$7FFF only when the header declares it; otherwise open bus.
/// </summary>
// perf-reviewed 2026-12-11: CpuRead/CpuWrite/PpuRead are one array index and a mask, the same shape as NROM; 0 B allocation by
// construction. Not measured on a CNROM image (NesPerformanceBenchmarkTests covers NROM only).
internal sealed class CnromMapper : INesMapper
{
    private const int ChrBankSize = 8 * 1024;

    private readonly byte[] _prg;
    private readonly byte[] _chr;
    private readonly byte[] _prgRam;
    private readonly int _prgRamMask; // size - 1 for a power-of-two size, -1 otherwise (modulo)
    private readonly bool _battery;
    private readonly bool _busConflicts;
    private readonly int _banks;
    private readonly NametableRam _nametables;
    private byte _register;
    private int _chrBase;
    private bool _batteryDirty;

    internal CnromMapper(NesCartridge cartridge)
    {
        _prg = cartridge.PrgRom;
        _chr = cartridge.ChrRom;
        // iNES 1.0 rule (nesdev "INES"): byte 8 = 0 means 8 KiB PRG-RAM. Real CNROM boards have none; the allocation
        // exists because the iNES 1.0 rule says so (ppu_read_buffer reports through $6000 on this header).
        _prgRam = new byte[cartridge.MapperRamSize];
        _prgRamMask = BitOperations.IsPow2(_prgRam.Length) ? _prgRam.Length - 1 : -1;
        _battery = cartridge.HasBatteryRam;
        _busConflicts = cartridge.Submapper == 2;
        _banks = _chr.Length / ChrBankSize;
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

        value = _prg[address & (_prg.Length - 1)];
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
            value &= _prg[address & (_prg.Length - 1)];
        }

        Select(value);
    }

    public byte PpuRead(ushort address) => address < 0x2000 ? _chr[_chrBase | address] : _nametables.Read(address);

    public void PpuWrite(ushort address, byte value)
    {
        if (address >= 0x2000)
        {
            _nametables.Write(address, value);
        }
    }

    public byte[]? BatteryRam => _battery && _prgRam.Length > 0 ? _prgRam : null;

    public bool BatteryDirty => _batteryDirty;

    public void ClearBatteryDirty() => _batteryDirty = false;

    public byte[] CaptureState()
    {
        var state = new byte[1 + _prgRam.Length + NametableRam.Size];
        state[0] = _register;
        _prgRam.AsSpan().CopyTo(state.AsSpan(1));
        _nametables.CopyTo(state.AsSpan(1 + _prgRam.Length));
        return state;
    }

    public void RestoreState(byte[] state)
    {
        if (state.Length != 1 + _prgRam.Length + NametableRam.Size)
        {
            throw new ArgumentException("CNROM state has the wrong size.", nameof(state));
        }

        Select(state[0]);
        state.AsSpan(1, _prgRam.Length).CopyTo(_prgRam);
        _nametables.CopyFrom(state.AsSpan(1 + _prgRam.Length));
    }

    private void Select(byte value)
    {
        _register = value;
        _chrBase = (value & 3) % _banks * ChrBankSize;
    }

    private int PrgRamIndex(ushort address)
    {
        int offset = address - 0x6000;
        return _prgRamMask >= 0 ? offset & _prgRamMask : offset % _prgRam.Length;
    }
}
