using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Devices.Fdc;

public sealed record Fdc8271State(byte Command, byte[] Parameters, byte[] Special, byte[] Buffer,
    int Position, int Expected, int Delay, byte Result, bool ResultFull, bool Interrupt, bool Request,
    bool Writing, int Drive, int Track, int Sector, int Size, int Count, bool Busy);

// Register and command descriptions: The Advanced Disk User Guide, chapter 3.
// Format and scan: Intel Peripheral Design Handbook (1979), pp. 1-120, 1-125, 1-129–1-131.
// Sector images provide decoded data. Flux, CRC errors and deleted marks are not represented.
public class Fdc8271
{
    private readonly IDiskImage?[] _disks = new IDiskImage?[2];
    private readonly byte[] _special = new byte[64];
    private readonly List<byte> _parameters = [];
    private byte[] _buffer = [];
    private byte _command, _result;
    private int _position, _expected, _delay, _drive, _track, _sector, _size, _count;
    private bool _resultFull, _interrupt, _request, _writing, _busy;

    public bool Interrupt => _interrupt;
    private int Side => (_special[0x23] >> 5) & 1;
    public void Insert(int drive, IDiskImage? disk)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _disks.Length);
        _disks[drive] = disk;
    }

    public void Reset()
    {
        Array.Clear(_special);
        _parameters.Clear();
        _buffer = [];
        _position = _expected = _delay = 0;
        _result = _command = 0;
        _expected = 0;
        _resultFull = _interrupt = _request = _writing = _busy = false;
        _special[0x17] = 0xC1;
    }

    public byte Read(int register)
    {
        switch (register)
        {
            case 0:
                return (byte)((_busy ? 0x80 : 0) | (_resultFull ? 0x10 : 0) |
                    (_interrupt ? 8 : 0) | (_request ? 4 : 0));
            case 1:
                byte result = _result;
                _resultFull = _interrupt = false;
                return result;
            case 4:
                if (!_request || _writing || _position >= _buffer.Length) return 0xFF;
                byte value = _buffer[_position++];
                DataConsumed();
                return value;
            default: return 0xFF;
        }
    }

    public void Write(int register, byte value)
    {
        switch (register)
        {
            case 0:
                if (_busy) return;
                _command = value;
                _resultFull = _interrupt = _request = false;
                _parameters.Clear();
                _expected = (value & 0x3F) switch
                {
                    0x0A or 0x12 or 0x16 or 0x1E or 0x1A => 2,
                    0x0B or 0x13 or 0x17 or 0x1F or 0x1B => 3,
                    0x00 or 0x04 or 0x23 => 5,
                    0x29 => 1, 0x2C => 0, 0x35 => 4, 0x3A => 2, 0x3D => 1,
                    _ => -1
                };
                _busy = true;
                if (_expected < 0) Complete(0x18, true);
                else if (_expected == 0) Execute();
                break;
            case 1:
                if (!_busy || _parameters.Count >= _expected) return;
                _parameters.Add(value);
                if (_parameters.Count == _expected) Execute();
                break;
            case 2:
                if (value != 0) Reset();
                break;
            case 4:
                if (!_request || !_writing || _position >= _buffer.Length) return;
                _buffer[_position++] = value;
                DataConsumed();
                break;
        }
    }

    private void Execute()
    {
        int op = _command & 0x3F;
        _drive = (_command & 0x80) != 0 ? 1 : 0;
        IDiskImage? disk = _disks[_drive];
        switch (op)
        {
            case 0x2C:
                Complete((byte)((_disks[1] is not null ? 0x40 : 0) |
                    (_disks[0] is not null ? 4 : 0) | (_special[0x12] == 0 ? 2 : 0) |
                    (_disks[0] is { IsWritable: false } ? 8 : 0)), false);
                return;
            case 0x3D: Complete(_special[_parameters[0] & 0x3F], false); return;
            case 0x3A:
                _special[_parameters[0] & 0x3F] = _parameters[1];
                _busy = false;
                return;
            case 0x35: _busy = false; return;
        }
        if (disk is null) { Complete(0x10, true); return; }
        _track = _parameters[0];
        if (_track >= disk.Tracks || Side >= disk.Sides) { Complete(0x18, true); return; }
        _special[_drive == 0 ? 0x12 : 0x1A] = (byte)_track;
        if (op == 0x29) { Complete(0, true); return; }
        if (op == 0x23)
        {
            if (!disk.IsWritable) { Complete(0x12, true); return; }
            _size = 128 << (_parameters[2] >> 5);
            _count = _parameters[2] & 31;
            if (_size != disk.SectorSize || _count != disk.GetSectorCount(_track, Side))
            { Complete(0x18, true); return; }
            _buffer = new byte[_count * 4];
            _writing = true;
            _position = 0;
            _delay = 64;
            return;
        }
        if (op == 0x1B)
        {
            int ids = _parameters[2];
            if (_parameters[1] != 0 || ids == 0 || ids > disk.GetSectorCount(_track, Side))
            { Complete(0x18, true); return; }
            _buffer = new byte[ids * 4];
            int idSizeCode = 0;
            for (int n = 128; n < disk.SectorSize; n *= 2) idSizeCode++;
            for (int i = 0; i < ids; i++)
            {
                _buffer[i * 4] = (byte)_track;
                _buffer[i * 4 + 1] = (byte)Side;
                _buffer[i * 4 + 2] = (byte)(disk.FirstSector + i);
                _buffer[i * 4 + 3] = (byte)idSizeCode;
            }
            _writing = false;
            _position = 0;
            _delay = 64;
            return;
        }
        _sector = _parameters[1];
        bool scan = op is 0x00 or 0x04;
        int sizeCode = _parameters.Count >= 3 ? _parameters[2] >> 5 : 0;
        _size = 128 << sizeCode;
        _count = _parameters.Count >= 3 ? _parameters[2] & 31 : 1;
        int step = scan ? _parameters[3] & 63 : 1;
        _writing = op is 0x0A or 0x0B;
        bool verify = op is 0x1E or 0x1F;
        if (_count == 0 || _size > disk.SectorSize || _sector < disk.FirstSector ||
            _sector + (_count - 1) * step >= disk.FirstSector + disk.GetSectorCount(_track, Side))
        { Complete(0x18, true); return; }
        if (scan)
        {
            if (_parameters[3] >> 6 == 3)
            { Complete(0x18, true); return; }
            _buffer = new byte[_size];
            _writing = true;
            _position = 0;
            _delay = 64;
            return;
        }
        if (_writing && !disk.IsWritable) { Complete(0x12, true); return; }
        _buffer = new byte[_size * _count];
        for (int i = 0; i < _count; i++)
            disk.ReadSector(_track, Side, _sector + i).Span[.._size].CopyTo(_buffer.AsSpan(i * _size));
        if (verify) { Complete(0, true); return; }
        _position = 0;
        _delay = 64;
    }

    private void DataConsumed()
    {
        _request = _interrupt = false;
        int op = _command & 0x3F;
        if (op is 0x00 or 0x04)
        {
            ScanDataConsumed();
            return;
        }
        if (_position == _buffer.Length)
        {
            if (op == 0x23) { Complete(FormatTrack(), true); return; }
            if (_writing && _disks[_drive] is { } disk)
            {
                for (int i = 0; i < _count; i++)
                {
                    byte[] sector = disk.ReadSector(_track, Side, _sector + i).ToArray();
                    _buffer.AsSpan(i * _size, _size).CopyTo(sector);
                    disk.WriteSector(_track, Side, _sector + i, sector);
                }
            }
            Complete(0, true);
        }
        else _delay = 64;
    }

    private byte FormatTrack()
    {
        if (_disks[_drive] is not { } disk) return 0x10;
        if (!disk.IsWritable) return 0x12;
        int sizeCode = _parameters[2] >> 5;
        int sectors = 0;
        for (int i = 0; i < _buffer.Length; i += 4)
        {
            int sectorIndex = _buffer[i + 2] - disk.FirstSector;
            if (_buffer[i] != _track || _buffer[i + 1] != Side || _buffer[i + 3] != sizeCode ||
                (uint)sectorIndex >= (uint)_count || (sectors & (1 << sectorIndex)) != 0)
                return 0x18;
            sectors |= 1 << sectorIndex;
        }

        byte[] data = new byte[_size];
        Array.Fill(data, (byte)0xE5);
        for (int i = 0; i < _count; i++)
            disk.WriteSector(_track, Side, disk.FirstSector + i, data);
        return 0;
    }

    private void ScanDataConsumed()
    {
        // The one-byte field counter wraps for the documented maximum of 256 bytes.
        int fieldLength = _parameters[4] == 0 ? 256 : _parameters[4];
        if (_position % fieldLength == 0)
        {
            if (_disks[_drive] is not { } disk) { Complete(0x10, true); return; }
            int start = _position - fieldLength;
            var data = disk.ReadSector(_track, Side, _sector).Span.Slice(start, fieldLength);
            int type = _parameters[3] >> 6;
            bool matched = true;
            bool equal = true;
            for (int i = 0; i < data.Length; i++)
            {
                int key = _buffer[start + i];
                if (key == 0xFF || key == data[i]) continue;
                equal = false;
                if (type == 1 && data[i] > key || type == 2 && data[i] < key) continue;
                matched = false;
                break;
            }
            if (matched)
            {
                // The controller latches its counters before decrementing for the final matched byte.
                int lastByte = _position - 1;
                _special[0x06] = (byte)_sector;
                _special[0x13] = (byte)(128 - lastByte % 128);
                _special[0x14] = (byte)((_size - 1 - lastByte) / 128);
                Complete(equal ? (byte)2 : (byte)4, true);
                return;
            }
        }
        if (_position == _size)
        {
            if (--_count == 0) { Complete(0, true); return; }
            _sector += _parameters[3] & 63;
            _position = 0;
        }
        _delay = 64;
    }

    private void Complete(byte result, bool interrupt)
    {
        _result = result;
        _resultFull = true;
        _interrupt = interrupt;
        _request = _busy = false;
        _delay = 0;
    }

    public void Advance(long cycles)
    {
        if (_delay <= 0) return;
        if (cycles >= _delay)
        {
            _delay = 0;
            _request = _interrupt = true;
        }
        else _delay -= (int)cycles;
    }

    public Fdc8271State CaptureState() => new(_command, [.. _parameters], (byte[])_special.Clone(),
        (byte[])_buffer.Clone(), _position, _expected, _delay, _result, _resultFull, _interrupt, _request,
        _writing, _drive, _track, _sector, _size, _count, _busy);

    public void RestoreState(Fdc8271State state)
    {
        if (state.Special.Length != _special.Length || state.Drive is < 0 or > 1 ||
            state.Position < 0 || state.Position > state.Buffer.Length)
            throw new InvalidDataException("Invalid 8271 state.");
        _command = state.Command;
        _parameters.Clear();
        _parameters.AddRange(state.Parameters);
        state.Special.CopyTo(_special, 0);
        _buffer = (byte[])state.Buffer.Clone();
        _position = state.Position; _expected = state.Expected; _delay = state.Delay;
        _result = state.Result; _resultFull = state.ResultFull; _interrupt = state.Interrupt;
        _request = state.Request; _writing = state.Writing; _drive = state.Drive;
        _track = state.Track; _sector = state.Sector; _size = state.Size; _count = state.Count;
        _busy = state.Busy;
    }
}
