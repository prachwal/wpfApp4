using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.AtariSt;

public sealed record AtariStAcsiSnapshot(byte[] Command, int CommandLength, int ExpectedLength, byte Status, bool InterruptPending, byte SenseKey = 0, byte SenseCode = 0);
public sealed record AtariStDmaSnapshot(ushort Mode, uint Address, byte SectorCount, int SectorByteCount, bool Error, Wd1793Snapshot Fdc,
    AtariStAcsiSnapshot? Acsi = null);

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
    private readonly AtariStDiskImage?[] _disks = new AtariStDiskImage?[2];
    private readonly byte[] _acsiCommand = new byte[13];
    private int _acsiCommandLength;
    private int _acsiExpectedLength;
    private byte _acsiStatus = 0xFF;
    private bool _acsiInterruptPending;
    private byte _acsiSenseKey;
    private byte _acsiSenseCode;
    private AtariStAcsiDiskImage? _acsiDisk;

    public string Name => "Atari ST DMA / WD1772 / ACSI";
    public Wd1793 Fdc => _fdc;
    public uint DmaAddress => _address;
    public byte SectorCount => _sectorCount;
    public bool Error => _dmaError;
    public AtariStDiskImage? Disk => _disks[0];
    public AtariStAcsiDiskImage? AcsiDisk => _acsiDisk;
    public AtariStDmaSnapshot CaptureState() => new(_mode, _address, _sectorCount, _sectorByteCount, _dmaError, _fdc.CaptureState(),
        new AtariStAcsiSnapshot((byte[])_acsiCommand.Clone(), _acsiCommandLength, _acsiExpectedLength, _acsiStatus, _acsiInterruptPending, _acsiSenseKey, _acsiSenseCode));
    public void RestoreState(AtariStDmaSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _mode = snapshot.Mode; _address = snapshot.Address; _sectorCount = snapshot.SectorCount;
        _sectorByteCount = snapshot.SectorByteCount; _dmaError = snapshot.Error; _fdc.RestoreState(snapshot.Fdc);
        Array.Clear(_acsiCommand);
        if (snapshot.Acsi is { Command.Length: 13 } acsi)
        {
            acsi.Command.CopyTo(_acsiCommand, 0);
            _acsiCommandLength = acsi.CommandLength;
            _acsiExpectedLength = acsi.ExpectedLength;
            _acsiStatus = acsi.Status;
            _acsiInterruptPending = acsi.InterruptPending;
            _acsiSenseKey = acsi.SenseKey;
            _acsiSenseCode = acsi.SenseCode;
        }
        else
        {
            _acsiCommandLength = _acsiExpectedLength = 0;
            _acsiStatus = 0xFF;
            _acsiInterruptPending = false;
            _acsiSenseKey = _acsiSenseCode = 0;
        }
    }

    public void AttachRam(Func<uint, byte> read, Action<uint, byte> write) { _readRam = read; _writeRam = write; }
    public void AttachMfp(Mfp68901 mfp) => _mfp = mfp;
    public void Insert(AtariStDiskImage image) => Insert(0, image);
    public void Insert(int driveIndex, AtariStDiskImage image)
    {
        if (driveIndex is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(driveIndex));
        ArgumentNullException.ThrowIfNull(image);
        _disks[driveIndex] = image;
        _fdc.Insert(driveIndex, image);
    }
    public void Eject() => Eject(0);
    public void Eject(int driveIndex)
    {
        if (driveIndex is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(driveIndex));
        _disks[driveIndex] = null;
        _fdc.Eject(driveIndex);
    }
    public AtariStDiskImage? GetDisk(int driveIndex) =>
        driveIndex is 0 or 1 ? _disks[driveIndex] : throw new ArgumentOutOfRangeException(nameof(driveIndex));
    public void InsertFloppyB(AtariStDiskImage image) => _fdc.Insert(1, image);
    public void EjectFloppyB() => _fdc.Eject(1);
    public void InsertAcsi(AtariStAcsiDiskImage image) => _acsiDisk = image ?? throw new ArgumentNullException(nameof(image));
    public AtariStAcsiDiskImage? EjectAcsi() { AtariStAcsiDiskImage? image = _acsiDisk; _acsiDisk = null; return image; }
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
    public void Reset()
    {
        _mode = 0x0080; _address = 0; _sectorCount = 0; _sectorByteCount = 0; _dmaError = false; _fdc.Reset();
        Array.Clear(_acsiCommand); _acsiCommandLength = _acsiExpectedLength = 0; _acsiStatus = 0xFF; _acsiInterruptPending = false; _acsiSenseKey = _acsiSenseCode = 0;
    }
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
            _mfp.GpipInput = _fdc.InterruptRequest || _acsiInterruptPending ? (byte)(gpip & 0xDF) : (byte)(gpip | 0x20);
        }
    }
    public void ApplyPsgPort(byte value)
    {
        // ST wiring: PSG port A bit 0 is inverted (1 = side 0, 0 = side 1); see FD-HD Programming in docs/emulation/atari-st.md.
        _fdc.SelectedSide = (value & 1) ^ 1;
        if ((value & 2) == 0) _fdc.SelectedDrive = 0;
        else if ((value & 4) == 0) _fdc.SelectedDrive = 1;
        else _fdc.SelectedDrive = 2;
    }

    private void WriteFdc(byte value)
    {
        if ((_mode & 0x10) != 0) { _sectorCount = value; _sectorByteCount = 0; _dmaError = false; return; }
        if ((_mode & 0x08) != 0) { WriteAcsiCommand(value); return; }
        _fdc.Out((ushort)((_mode >> 1) & 3), value);
    }
    private byte ReadFdc()
    {
        if ((_mode & 0x10) != 0) return 0xFF;
        if ((_mode & 0x08) != 0)
        {
            _acsiInterruptPending = false;
            return _acsiStatus;
        }
        return _fdc.In((ushort)((_mode >> 1) & 3));
    }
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

    private void WriteAcsiCommand(byte value)
    {
        if ((_mode & 0x02) == 0)
        {
            Array.Clear(_acsiCommand);
            _acsiCommandLength = 0;
            _acsiExpectedLength = (value & 0x1F) == 0x1F ? -1 : 6;
        }
        if (_acsiExpectedLength == 0 || _acsiCommandLength >= _acsiCommand.Length) return;
        _acsiCommand[_acsiCommandLength++] = value;
        if (_acsiExpectedLength == -1 && _acsiCommandLength == 2) _acsiExpectedLength = 1 + ScsiCdbLength(value);
        if (_acsiCommandLength == _acsiExpectedLength) ExecuteAcsiCommand();
        else if ((_acsiCommand[0] >> 5) == 0 && _acsiDisk is not null)
        {
            _acsiInterruptPending = true;
            UpdateMfpGpip();
        }
    }

    private void UpdateMfpGpip()
    {
        if (_mfp is null) return;
        var gpip = _mfp.GpipInput;
        _mfp.GpipInput = _fdc.InterruptRequest || _acsiInterruptPending ? (byte)(gpip & 0xDF) : (byte)(gpip | 0x20);
    }

    private static int ScsiCdbLength(byte opcode) => (opcode >> 5) switch { 0 => 6, 1 or 2 => 10, 4 => 16, 5 => 12, _ => 6 };

    private void ExecuteAcsiCommand()
    {
        int target = _acsiCommand[0] >> 5;
        if (target != 0 || _acsiDisk is null)
        {
            _acsiStatus = 0xFF; // No target answered.
            _dmaError = false;
            _acsiInterruptPending = false;
            return;
        }

        byte opcode = _acsiExpectedLength == 11 ? _acsiCommand[1] : (byte)(_acsiCommand[0] & 0x1F);
        int lun = _acsiExpectedLength == 11 ? 0 : _acsiCommand[1] >> 5;
        if (opcode != 0x03) _acsiSenseKey = _acsiSenseCode = 0;
        byte error = lun == 0 ? opcode switch
        {
            0x00 => (byte)0,
            0x03 => TransferRequestSense(_acsiCommand[_acsiExpectedLength == 11 ? 7 : 4]),
            0x08 => TransferSectors(readSector: true, GetStandardLba(), GetStandardBlockCount()),
            0x0A => TransferSectors(readSector: false, GetStandardLba(), GetStandardBlockCount()),
            0x12 when _acsiExpectedLength == 6 => TransferInquiry(_acsiCommand[4]),
            0x25 when _acsiExpectedLength == 11 => TransferReadCapacity(),
            0x28 when _acsiExpectedLength == 11 => TransferSectors(readSector: true, GetExtendedLba(), GetExtendedBlockCount()),
            0x2A when _acsiExpectedLength == 11 => TransferSectors(readSector: false, GetExtendedLba(), GetExtendedBlockCount()),
            _ => SetSense(5, 0x20)
        } : SetSense(5, 0x25);

        _acsiStatus = error == 0 ? (byte)0x00 : (byte)0x02;
        _dmaError = false;
        _acsiInterruptPending = true;
    }

    private int GetStandardLba() => ((_acsiCommand[1] & 0x1F) << 16) | (_acsiCommand[2] << 8) | _acsiCommand[3];
    private int GetStandardBlockCount() => _acsiCommand[4];
    private int GetExtendedLba() => (_acsiCommand[3] << 24) | (_acsiCommand[4] << 16) | (_acsiCommand[5] << 8) | _acsiCommand[6];
    private int GetExtendedBlockCount() => (_acsiCommand[8] << 8) | _acsiCommand[9];

    private byte SetSense(byte key, byte code) { _acsiSenseKey = key; _acsiSenseCode = code; return 1; }
    private byte TransferRequestSense(byte allocationLength)
    {
        Span<byte> data = stackalloc byte[18]; data.Clear(); data[0] = 0x70; data[2] = _acsiSenseKey; data[7] = 10; data[12] = _acsiSenseCode;
        byte result = TransferResponse(data[..Math.Min(allocationLength, data.Length)]);
        _acsiSenseKey = _acsiSenseCode = 0;
        return result;
    }

    private byte TransferSectors(bool readSector, int lba, int blockCount)
    {
        if (blockCount == 0) return SetSense(5, 0x24); // DMA sector-count register cannot encode a 256-sector transfer.
        if (blockCount > byte.MaxValue || blockCount != _sectorCount) return SetSense(5, 0x24);
        if (lba < 0 || lba + blockCount > _acsiDisk!.SectorCount) return SetSense(5, 0x21);
        if (!readSector && !_acsiDisk.IsWritable) return SetSense(7, 0x27);
        if (_readRam is null || _writeRam is null) return SetSense(4, 0x44);

        Span<byte> sector = stackalloc byte[AtariStAcsiDiskImage.SectorSize];
        for (int block = 0; block < blockCount; block++)
        {
            if (readSector)
            {
                if (!_acsiDisk.TryReadSector(lba + block, sector)) return SetSense(5, 0x21);
                for (int index = 0; index < sector.Length; index++)
                {
                    if (_address >= 0x0040_0000) return SetSense(5, 0x24);
                    _writeRam(_address, sector[index]);
                    _address = (_address + 1) & 0x00FF_FFFF;
                }
            }
            else
            {
                for (int index = 0; index < sector.Length; index++)
                {
                    if (_address >= 0x0040_0000) return SetSense(5, 0x24);
                    sector[index] = _readRam(_address);
                    _address = (_address + 1) & 0x00FF_FFFF;
                }
                if (!_acsiDisk.TryWriteSector(lba + block, sector)) return SetSense(7, 0x27);
            }
            _sectorCount--;
        }
        return 0;
    }

    private byte TransferInquiry(byte allocationLength)
    {
        if (_sectorCount == 0 || _readRam is null || _writeRam is null) return SetSense(5, 0x24);
        Span<byte> data = stackalloc byte[36];
        data.Clear();
        data[0] = 0; data[1] = 0; data[2] = 1; data[3] = 1; data[4] = 31;
        "ATARI   "u8.CopyTo(data[8..16]);
        "ACSI DISK       "u8.CopyTo(data[16..32]);
        "1.0 "u8.CopyTo(data[32..36]);
        return TransferResponse(data[..Math.Min(allocationLength, data.Length)]);
    }

    private byte TransferReadCapacity()
    {
        if (_sectorCount == 0 || _readRam is null || _writeRam is null) return SetSense(5, 0x24);
        Span<byte> data = stackalloc byte[8];
        uint lastLba = (uint)(_acsiDisk!.SectorCount - 1);
        data[0] = (byte)(lastLba >> 24); data[1] = (byte)(lastLba >> 16); data[2] = (byte)(lastLba >> 8); data[3] = (byte)lastLba;
        data[4] = 0; data[5] = 0; data[6] = 2; data[7] = 0; // 512-byte block size.
        return TransferResponse(data);
    }

    private byte TransferResponse(ReadOnlySpan<byte> response)
    {
        if (response.Length > _sectorCount * AtariStAcsiDiskImage.SectorSize) return SetSense(5, 0x24);
        foreach (byte value in response)
        {
            if (_address >= 0x0040_0000) return SetSense(5, 0x24);
            _writeRam!(_address, value);
            _address = (_address + 1) & 0x00FF_FFFF;
        }
        _sectorCount = 0;
        return 0;
    }
}
