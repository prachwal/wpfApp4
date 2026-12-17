using System.Collections.Concurrent;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.X68000;

public sealed record X68000StorageState(byte[] Dma, byte[] Command, byte[] Result, byte[] Sector, byte[] Cylinders,
    byte[] Interrupts, int CommandCount, int CommandLength, int ResultIndex, int ResultCount, int SectorIndex,
    int SectorLength, int Phase, long Delay, bool Request, bool FdcIrq, byte DriveControl, byte DriveSelect,
    byte IocMask, byte IocVector, int DmaIrqs, bool FddIrq = false);

/// <summary>uPD72065 sector interface, IOC and HD63450 byte transfers.</summary>
public sealed class X68000Storage : IFloppyController
{
    private readonly X68000Bus _bus;
    private readonly int _cpuHz;
    private readonly IDiskImage?[] _disks = new IDiskImage?[4];
    private readonly ConcurrentQueue<(int Drive, IDiskImage? Disk)> _mediaChanges = new();
    private volatile bool _mediaPending;
    private readonly long[] _activity = new long[4];
    private long _clock;
    private readonly byte[] _dma = new byte[256];
    private readonly byte[] _command = new byte[9];
    private readonly byte[] _result = new byte[7];
    private readonly byte[] _sector = new byte[8192];
    private readonly byte[] _cylinders = new byte[4];
    private readonly byte[] _interrupts = new byte[8];
    private int _commandCount, _commandLength, _resultIndex, _resultCount, _sectorIndex, _sectorLength, _phase;
    private long _delay;
    private bool _request, _fdcIrq, _fddIrq;
    private byte _driveControl, _driveSelect, _iocMask, _iocVector;
    private int _dmaIrqs;

    public X68000Storage(X68000Bus bus, int cpuHz) { _bus = bus; _cpuHz = cpuHz; Reset(); }
    public void InsertDisk(int drive, IDiskImage? image) { _disks[drive] = image; _fddIrq = true; }
    public void QueueMedia(int drive, IDiskImage? image)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, 4);
        _mediaChanges.Enqueue((drive, image));
        _mediaPending = true;
    }
    public DriveActivity GetActivity(int drive) => _clock - _activity[drive] < _cpuHz / 8 ? DriveActivity.Read : DriveActivity.Idle;
    public int InterruptLevel => _dmaIrqs != 0 ? 3 : ((_fdcIrq && (_iocMask & 4) != 0) || (_fddIrq && (_iocMask & 2) != 0)) ? 1 : 0;
    public byte Acknowledge(int level)
    {
        if (level == 3 && _dmaIrqs != 0)
        {
            int channel = 0;
            for (int i = 1; i < 4; i++)
                if ((_dmaIrqs & (1 << i)) != 0 && ((_dmaIrqs & (1 << channel)) == 0 || _dma[i * 64 + 0x2D] < _dma[channel * 64 + 0x2D])) channel = i;
            _dmaIrqs &= ~(1 << channel);
            return _dma[channel * 64 + ((_dma[channel * 64] & 0x10) != 0 ? 0x27 : 0x25)];
        }
        if (level == 1 && _fdcIrq && (_iocMask & 4) != 0) { _fdcIrq = false; return _iocVector; }
        if (level == 1 && _fddIrq && (_iocMask & 2) != 0) { _fddIrq = false; return (byte)(_iocVector | 1); }
        return 0x18;
    }

    public byte Read(uint address)
    {
        if (address is >= 0xE84000 and < 0xE86000) return _dma[(int)((address - 0xE84000) & 255)];
        if (address is >= 0xE94000 and <= 0xE94007)
        {
            if ((address & 1) == 0) return 0xFF;
            return (address & 7) switch
            {
                1 => _phase switch { 0 => 0x80, 1 => 0x90, 2 => (byte)(_command[0] % 32 == 6 ? 0xF0 : 0xB0), _ => 0xD0 },
                3 => ReadFdcData(),
                5 => _disks[SelectedDrive] is null ? (byte)0 : (byte)0x80,
                _ => 0xFF
            };
        }
        if (address is >= 0xE9C000 and < 0xE9E000)
            return (address & 3) == 1 ? (byte)(0x20 | _iocMask | (_fdcIrq ? 0x80 : 0) | (_fddIrq ? 0x40 : 0)) : (byte)0;
        return 0xFF;
    }

    public void Write(uint address, byte value)
    {
        if (address is >= 0xE84000 and < 0xE86000)
        {
            int offset = (int)((address - 0xE84000) & 255), channel = offset / 64, reg = offset & 63;
            int baseOffset = channel * 64;
            if (reg == 0) _dma[offset] &= (byte)~(value & 0xF6);
            else if (reg == 7)
            {
                _dma[offset] = value;
                if ((value & 0x80) != 0) { _dma[baseOffset] = 8; _dma[baseOffset + 1] = 0; _dmaIrqs &= ~(1 << channel); if (_request) TransferDma(channel); }
                if ((value & 0x10) != 0) FinishDma(channel, true);
                if ((value & 0x20) != 0) _dma[baseOffset] &= 0xF7;
                if ((value & 0x40) != 0) _dma[baseOffset] |= 8;
            }
            else _dma[offset] = value;
            return;
        }
        if (address is >= 0xE94000 and <= 0xE94007 && (address & 1) != 0)
        {
            switch (address & 7)
            {
                case 3: WriteFdcData(value); break;
                case 5: _driveControl = value; break;
                case 7: _driveSelect = value; break;
            }
            return;
        }
        if (address is >= 0xE9C000 and < 0xE9E000 && (address & 1) != 0)
        {
            if ((address & 3) == 1) _iocMask = (byte)(value & 15);
            else _iocVector = (byte)(value & 0xFC);
        }
    }

    private int SelectedDrive => _driveSelect & 3;
    private int CommandDrive => _command[1] & 3;
    private int ByteCycles => Math.Max(1, _cpuHz / ((_driveSelect & 0x10) != 0 ? 37_500 : 62_500));

    private byte ReadFdcData()
    {
        if (_phase == 2 && (_command[0] & 31) == 6 && _request) return ReadSectorByte();
        if (_phase != 3 || _resultIndex >= _resultCount) return 0xFF;
        _fdcIrq = false;
        byte result = _result[_resultIndex++];
        if (_resultIndex == _resultCount) _phase = 0;
        return result;
    }

    private void WriteFdcData(byte value)
    {
        if (_phase == 2 && (_command[0] & 31) == 5 && _request) { WriteSectorByte(value); return; }
        if (_phase == 0)
        {
            _commandCount = 0;
            _commandLength = (value & 31) switch { 3 => 3, 4 or 7 or 10 => 2, 5 or 6 => 9, 8 => 1, 15 => 3, _ => 0 };
            if (_commandLength == 0) { Result(false, 0x80); return; }
            _phase = 1;
        }
        if (_phase != 1) return;
        _command[_commandCount++] = value;
        if (_commandCount == _commandLength) Execute();
    }

    private void Execute()
    {
        int drive = CommandDrive;
        switch (_command[0] & 31)
        {
            case 3: _phase = 0; break;
            case 4:
                IDiskImage? disk = _disks[drive];
                Result(false, (byte)((_command[1] & 7) | (_cylinders[drive] == 0 ? 0x10 : 0) |
                    (disk is null ? 0 : 0x20 | (disk.IsWritable ? 0 : 0x40) | (disk.Sides > 1 ? 8 : 0))));
                break;
            case 7 or 15:
                _phase = 4; _delay = Math.Max(1, _cpuHz / 1000); break;
            case 8:
                int pending = Array.FindIndex(_interrupts, 0, 4, static b => b != 0);
                if (pending < 0) Result(false, 0x80);
                else { byte status = _interrupts[pending]; _interrupts[pending] = 0; Result(false, status, _cylinders[pending]); }
                break;
            case 10:
                if (_disks[drive] is not { } idDisk) Result(true, (byte)(0x48 | drive), 0, 0, 0, 0, 0, 0);
                else Result(true, (byte)(_command[1] & 7), 0, 0, _cylinders[drive], (byte)((_command[1] >> 2) & 1),
                    (byte)idDisk.FirstSector, (byte)SizeCode(idDisk.SectorSize));
                break;
            case 5 or 6: StartSector(); break;
        }
    }

    private static int SizeCode(int size) => size switch { 128 => 0, 256 => 1, 512 => 2, 1024 => 3, 2048 => 4, 4096 => 5, 8192 => 6, _ => -1 };

    private void StartSector()
    {
        int drive = CommandDrive, c = _command[2], h = _command[3], r = _command[4];
        IDiskImage? disk = _disks[drive];
        if (disk is null || (_driveSelect & 0x80) == 0) { FinishFdc(0x48, 0, 0); return; }
        if ((_command[0] & 31) == 5 && !disk.IsWritable) { FinishFdc(0x40, 2, 0); return; }
        if (c >= disk.Tracks || h >= disk.Sides || r < disk.FirstSector || r >= disk.FirstSector + disk.SectorsPerTrack || SizeCode(disk.SectorSize) != _command[5] || disk.SectorSize > _sector.Length)
        { FinishFdc(0x40, 4, 0); return; }
        _sectorLength = disk.SectorSize; _sectorIndex = 0;
        if ((_command[0] & 31) == 6) disk.ReadSector(c, h, r).Span.CopyTo(_sector);
        _phase = 2; _request = false; _delay = ByteCycles; _activity[drive] = _clock;
    }

    private byte ReadSectorByte() { byte value = _sector[_sectorIndex++]; NextByte(); return value; }
    private void WriteSectorByte(byte value) { _sector[_sectorIndex++] = value; NextByte(); }
    private void NextByte()
    {
        _request = false;
        if (_sectorIndex < _sectorLength) { _delay = ByteCycles; return; }
        if ((_command[0] & 31) == 5) _disks[CommandDrive]!.WriteSector(_command[2], _command[3], _command[4], _sector.AsSpan(0, _sectorLength));
        if (_command[4] < _command[6]) { _command[4]++; StartSector(); }
        else FinishFdc(0, 0, 0);
    }

    private void FinishFdc(byte st0, byte st1, byte st2) => Result(true, (byte)(st0 | (_command[1] & 7)), st1, st2,
        _command[2], _command[3], _command[4], _command[5]);
    private void Result(bool irq, params byte[] bytes)
    {
        bytes.CopyTo(_result, 0); _resultCount = bytes.Length; _resultIndex = 0; _phase = 3; _request = false; _fdcIrq |= irq;
    }

    public void Advance(long cycles)
    {
        if (_mediaPending)
        {
            _mediaPending = false;
            while (_mediaChanges.TryDequeue(out var change)) InsertDisk(change.Drive, change.Disk);
        }
        if (cycles <= 0) return;
        _clock += cycles;
        while (cycles > 0 && _phase is 2 or 4)
        {
            if (cycles < _delay) { _delay -= cycles; return; }
            cycles -= _delay;
            _delay = 0;
            if (_phase == 2 && _request) { FinishFdc(0x40, 0x10, 0); return; }
            AdvanceEvent();
        }
    }

    private void AdvanceEvent()
    {
        if (_phase == 4)
        {
            int drive = CommandDrive;
            _cylinders[drive] = (_command[0] & 31) == 7 ? (byte)0 : _command[2];
            _interrupts[drive] = (byte)(0x20 | drive); _fdcIrq = true; _phase = 0; return;
        }
        _request = true;
        TransferDma(0);
        if (_request) _delay = ByteCycles * 2;
    }

    private void TransferDma(int channel)
    {
        int b = channel * 64;
        if ((_dma[b] & 8) == 0 || (_dma[b + 5] & 3) != 2 || channel != 0 || !_request) return;
        bool toMemory = (_dma[b + 5] & 0x80) != 0;
        if (toMemory != ((_command[0] & 31) == 6)) { FinishDma(channel, true); return; }
        uint memory = Read32(b + 12);
        int count = (_dma[b + 10] << 8) | _dma[b + 11];
        if (count == 0) { FinishDma(channel, true); return; }
        if (toMemory) _bus.Write(memory, ReadSectorByte()); else WriteSectorByte(_bus.Read(memory));
        int step = (_dma[b + 6] >> 2) & 3;
        if (step == 1) memory++; else if (step == 2) memory--;
        Write32(b + 12, memory); count--; _dma[b + 10] = (byte)(count >> 8); _dma[b + 11] = (byte)count;
        if (count == 0)
        {
            FinishDma(channel, false);
            if (_phase == 2) FinishFdc(0, 0, 0); // terminal count
        }
    }

    public void RequestAdpcm()
    {
        const int b = 3 * 64;
        if ((_dma[b] & 8) == 0 || (_dma[b + 5] & 3) != 2) return;
        int count = (_dma[b + 10] << 8) | _dma[b + 11];
        if ((_dma[b + 5] & 0x80) != 0 || count == 0) { FinishDma(3, true); return; }
        uint memory = Read32(b + 12);
        _bus.Write(0xE92003, _bus.Read(memory));
        int step = (_dma[b + 6] >> 2) & 3;
        if (step == 1) memory++; else if (step == 2) memory--;
        Write32(b + 12, memory); count--; _dma[b + 10] = (byte)(count >> 8); _dma[b + 11] = (byte)count;
        if (count == 0) FinishDma(3, false);
    }

    private uint Read32(int b) => ((uint)_dma[b] << 24) | ((uint)_dma[b + 1] << 16) | ((uint)_dma[b + 2] << 8) | _dma[b + 3];
    private void Write32(int b, uint value) { _dma[b] = (byte)(value >> 24); _dma[b + 1] = (byte)(value >> 16); _dma[b + 2] = (byte)(value >> 8); _dma[b + 3] = (byte)value; }
    private void FinishDma(int channel, bool error)
    {
        int b = channel * 64;
        _dma[b] = error ? (byte)0x10 : (byte)0x80; _dma[b + 1] = error ? (byte)0x0B : (byte)0;
        if ((_dma[b + 7] & 8) != 0) _dmaIrqs |= 1 << channel;
    }

    public void Reset()
    {
        Array.Clear(_dma); Array.Clear(_cylinders); Array.Clear(_interrupts);
        for (int i = 0; i < 4; i++) { _dma[i * 64 + 0x25] = 15; _dma[i * 64 + 0x27] = 15; }
        _phase = _commandCount = _commandLength = _resultIndex = _resultCount = _sectorIndex = _sectorLength = _dmaIrqs = 0;
        _delay = _clock = 0; _request = _fdcIrq = _fddIrq = false; _driveControl = _driveSelect = _iocMask = _iocVector = 0;
        Array.Fill(_activity, long.MinValue / 2);
    }

    public X68000StorageState Capture() => new((byte[])_dma.Clone(), (byte[])_command.Clone(), (byte[])_result.Clone(),
        (byte[])_sector.Clone(), (byte[])_cylinders.Clone(), (byte[])_interrupts.Clone(), _commandCount, _commandLength,
        _resultIndex, _resultCount, _sectorIndex, _sectorLength, _phase, _delay, _request, _fdcIrq, _driveControl, _driveSelect, _iocMask, _iocVector, _dmaIrqs, _fddIrq);

    public void Restore(X68000StorageState state)
    {
        if (state.Dma.Length != 256 || state.Command.Length != 9 || state.Result.Length != 7 || state.Sector.Length != 8192 ||
            state.Cylinders.Length != 4 || state.Interrupts.Length != 8 || state.Phase is < 0 or > 4 ||
            state.CommandCount is < 0 or > 9 || state.CommandLength is < 0 or > 9 || state.ResultIndex < 0 ||
            state.ResultCount is < 0 or > 7 || state.ResultIndex > state.ResultCount || state.SectorIndex < 0 ||
            state.SectorLength is < 0 or > 8192 || state.SectorIndex > state.SectorLength)
            throw new ArgumentException("Invalid X68000 storage state.", nameof(state));
        state.Dma.CopyTo(_dma, 0); state.Command.CopyTo(_command, 0); state.Result.CopyTo(_result, 0);
        state.Sector.CopyTo(_sector, 0); state.Cylinders.CopyTo(_cylinders, 0); state.Interrupts.CopyTo(_interrupts, 0);
        _commandCount = state.CommandCount; _commandLength = state.CommandLength; _resultIndex = state.ResultIndex;
        _resultCount = state.ResultCount; _sectorIndex = state.SectorIndex; _sectorLength = state.SectorLength;
        _phase = state.Phase; _delay = state.Delay; _request = state.Request; _fdcIrq = state.FdcIrq;
        _driveControl = state.DriveControl; _driveSelect = state.DriveSelect; _iocMask = state.IocMask;
        _iocVector = state.IocVector; _dmaIrqs = state.DmaIrqs; _fddIrq = state.FddIrq;
    }
}
