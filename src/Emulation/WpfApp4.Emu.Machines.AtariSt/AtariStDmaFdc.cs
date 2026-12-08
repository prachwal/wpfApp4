using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.AtariSt;

public sealed record AtariStDmaSnapshot(ushort Mode, uint Address, byte SectorCount, int SectorByteCount, bool Error, Wd1793Snapshot Fdc);

public sealed class AtariStDmaFdc : IDevice
{
    private readonly Wd1793 _fdc = new(byteCycles: 256, cpuClockHz: AtariStProfile.All[0].CpuClockHz, indexCyclesPerRevolution: 8_000_000, indexPulseCycles: 80_000, doubleDensity: true);
    private Func<uint, byte>? _readRam;
    private Action<uint, byte>? _writeRam;
    private ushort _mode;
    private uint _address;
    private byte _sectorCount;
    private int _sectorByteCount;
    private bool _dmaError;
    private Mfp68901? _mfp;

    public string Name => "Atari ST DMA / WD1772";
    public Wd1793 Fdc => _fdc;
    public uint DmaAddress => _address;
    public byte SectorCount => _sectorCount;
    public bool Error => _dmaError;
    public AtariStDmaSnapshot CaptureState() => new(_mode, _address, _sectorCount, _sectorByteCount, _dmaError, _fdc.CaptureState());
    public void RestoreState(AtariStDmaSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _mode = snapshot.Mode; _address = snapshot.Address; _sectorCount = snapshot.SectorCount;
        _sectorByteCount = snapshot.SectorByteCount; _dmaError = snapshot.Error; _fdc.RestoreState(snapshot.Fdc);
    }

    public void AttachRam(Func<uint, byte> read, Action<uint, byte> write) { _readRam = read; _writeRam = write; }
    public void AttachMfp(Mfp68901 mfp) => _mfp = mfp;
    public void Insert(AtariStDiskImage image) => _fdc.Insert(0, image);
    public void Eject() => _fdc.Eject(0);
    public byte ReadByte(uint address) => address switch
    {
        0x00FF_8609 => (byte)(_address >> 16), 0x00FF_860B => (byte)(_address >> 8), 0x00FF_860D => (byte)_address,
        0x00FF_8604 or 0x00FF_8606 => 0xFF,
        0x00FF_8605 => ReadFdc(), 0x00FF_8607 => Status, _ => 0xFF
    };
    public byte Status => (byte)((_dmaError ? 0 : 1) | (_sectorCount != 0 ? 2 : 0) | (_fdc.Drq ? 4 : 0));
    public void WriteByte(uint address, byte value)
    {
        switch (address)
        {
            case 0x00FF_8609: _address = (_address & 0x00_FFFF) | ((uint)value << 16); break;
            case 0x00FF_860B: _address = (_address & 0xFF_00FF) | ((uint)value << 8); break;
            case 0x00FF_860D: _address = (_address & 0xFFFF_00) | value; break;
            case 0x00FF_8605: WriteFdc(value); break;
            case 0x00FF_8606: _mode = (ushort)((_mode & 0x00FF) | (value << 8)); break;
            case 0x00FF_8607: _mode = (ushort)((_mode & 0xFF00) | value); break;
        }
    }
    public void WriteWord(uint address, ushort value)
    {
        if (address == 0x00FF_8606) { _mode = value; return; }
        if (address == 0x00FF_8604) { WriteFdc((byte)value); return; }
    }
    public void Reset() { _mode = 0x0080; _address = 0; _sectorCount = 0; _sectorByteCount = 0; _dmaError = false; _fdc.Reset(); }
    public void Advance(long cycles)
    {
        while (cycles > 0)
        {
            var untilEvent = _fdc.CyclesUntilEvent;
            var quantum = (int)Math.Min(cycles, Math.Max(1, Math.Min(untilEvent, int.MaxValue)));
            _fdc.Advance(quantum);
            cycles -= quantum;
            while (_fdc.Drq && _sectorCount != 0) TransferByte();
        }
        if (_mfp is not null)
        {
            var gpip = _mfp.GpipInput;
            _mfp.GpipInput = _fdc.InterruptRequest ? (byte)(gpip & 0xDF) : (byte)(gpip | 0x20);
        }
    }
    public void ApplyPsgPort(byte value)
    {
        // ST wiring: PSG port A bit 0 is inverted (1 = side 0, 0 = side 1); see FD-HD Programming in docs/emulation/atari-st.md.
        _fdc.SelectedSide = (value & 1) ^ 1;
        if ((value & 2) == 0) _fdc.SelectedDrive = 0;
        else if ((value & 4) == 0) _fdc.SelectedDrive = 1;
    }

    private void WriteFdc(byte value)
    {
        if ((_mode & 0x10) != 0) { _sectorCount = value; _sectorByteCount = 0; _dmaError = false; return; }
        _fdc.Out((ushort)((_mode >> 1) & 3), value);
    }
    private byte ReadFdc() => (_mode & 0x10) != 0 ? (byte)0xFF : _fdc.In((ushort)((_mode >> 1) & 3));
    private void TransferByte()
    {
        if (_readRam is null || _writeRam is null) { _dmaError = true; _sectorCount = 0; return; }
        if ((_mode & 0x0100) == 0)
        {
            if (_address >= 0x0040_0000) { _dmaError = true; _sectorCount = 0; return; }
            _writeRam(_address, _fdc.In(3));
        }
        else _fdc.Out(3, _readRam(_address));
        _address = (_address + 1) & 0x00FF_FFFF;
        if (++_sectorByteCount == 512)
        {
            _sectorByteCount = 0;
            if (_sectorCount != 0) _sectorCount--;
        }
    }
}
