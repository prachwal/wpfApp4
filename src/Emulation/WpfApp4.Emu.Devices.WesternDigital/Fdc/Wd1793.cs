using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Fdc;

public sealed record Wd1793Snapshot(byte Status, byte Track, byte Sector, byte Data, byte Command, int Drive, int Side,
    int TransferIndex, int TargetTrack, int TargetHeadTrack, long CyclesRemaining, byte[]? Transfer, bool Writing,
    bool TransferStarted, bool LastStepIn, bool HeadLoaded, bool Type2Status, bool MotorOn, byte ForceInterruptConditions,
    long IndexPhaseCycles, long Clock, bool InterruptRequest, int[] HeadTracks,
    long[] LastBusyClock, bool[] LastBusyWrite, bool? DoubleDensity = null, int? ByteCycles = null,
    bool CompletionPending = false);

public sealed class Wd1793 : IPortMapped, IFloppyController
{
    private const byte Busy = 0x01, DataRequest = 0x02, Index = 0x02, LostData = 0x04, TrackZero = 0x04, RecordNotFoundOrSeekError = 0x10, HeadLoadedOrWriteFault = 0x20, WriteProtect = 0x40, NotReady = 0x80;
    private readonly IDiskImage?[] _drives = new IDiskImage?[4];
    private readonly int[] _headTracks = new int[4];
    private readonly int _commandCycles;
    private int _byteCycles;
    private readonly long _cpuClockHz, _headLoadDelayCycles;
    private readonly long _indexCyclesPerRevolution, _indexPulseCycles;
    private bool _doubleDensity;
    private readonly bool _wd1770Status;
    private readonly bool _delayedSectorCompletion;
    private bool _completionPending;
    private byte _status, _track, _sector = 1, _data, _command;
    private int _drive, _side, _transferIndex, _targetTrack, _targetHeadTrack;
    private long _cyclesRemaining;
    private byte[]? _transfer;
    private bool _writing;
    private bool _transferStarted;
    private bool _lastStepIn;
    private bool _headLoaded;
    private bool _type2Status;
    private bool _motorOn = true;
    private byte _forceInterruptConditions;
    private long _indexPhaseCycles;
    private readonly System.Collections.Concurrent.ConcurrentQueue<(int Drive, IDiskImage? Image)> _pendingMedia = new();
    private readonly long[] _lastBusyClock = [long.MinValue / 2, long.MinValue / 2, long.MinValue / 2, long.MinValue / 2];
    private readonly bool[] _lastBusyWrite = new bool[4];
    private long _clock;

    public Wd1793(int commandCycles = 100, int byteCycles = 32, long cpuClockHz = 2_500_000,
        long indexCyclesPerRevolution = 500_000, long indexPulseCycles = 10_000, long? headLoadDelayCycles = null,
        bool doubleDensity = false, bool wd1770Status = false, bool delayedSectorCompletion = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(commandCycles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(byteCycles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cpuClockHz);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(indexCyclesPerRevolution);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(indexPulseCycles);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(indexPulseCycles, indexCyclesPerRevolution);
        ArgumentOutOfRangeException.ThrowIfNegative(headLoadDelayCycles ?? 0);
        _commandCycles = commandCycles; _byteCycles = byteCycles; _cpuClockHz = cpuClockHz;
        _indexCyclesPerRevolution = indexCyclesPerRevolution;
        _indexPulseCycles = indexPulseCycles;
        _doubleDensity = doubleDensity;
        _wd1770Status = wd1770Status;
        _delayedSectorCompletion = delayedSectorCompletion;
        _headLoadDelayCycles = headLoadDelayCycles ?? MillisecondsToCycles(cpuClockHz, 15);
    }

    /// <summary>
    /// Optional record type of a sector, as the status bits 5 and 6 report it after a read: the data address mark.
    /// Arguments: image, track, side, sector. Null (the default) means every sector has the normal mark.
    /// </summary>
    public Func<IDiskImage, int, int, int, byte>? RecordTypeStatus { get; set; }

    public void SetDensity(bool doubleDensity)
    {
        _doubleDensity = doubleDensity;
        _byteCycles = Math.Max(1, (int)(_cpuClockHz * (doubleDensity ? 32 : 64) / 1_000_000));
    }

    public string Name => "WD1793";
    public bool InterruptRequest { get; private set; }
    public bool IsBusy => (_status & Busy) != 0;
    /// <summary>Cycles until the next command/byte event, used by byte-DMA adapters that must service DRQ at its edge.</summary>
    public long CyclesUntilEvent => _cyclesRemaining > 0 ? _cyclesRemaining : long.MaxValue;
    public Wd1793Snapshot CaptureState() => new(_status, _track, _sector, _data, _command, _drive, _side,
        _transferIndex, _targetTrack, _targetHeadTrack, _cyclesRemaining, _transfer is null ? null : (byte[])_transfer.Clone(),
        _writing, _transferStarted, _lastStepIn, _headLoaded, _type2Status, _motorOn, _forceInterruptConditions,
        _indexPhaseCycles, _clock, InterruptRequest, (int[])_headTracks.Clone(),
        (long[])_lastBusyClock.Clone(), (bool[])_lastBusyWrite.Clone(), _doubleDensity, _byteCycles, _completionPending);

    public void RestoreState(Wd1793Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.HeadTracks.Length != 4 || snapshot.LastBusyClock.Length != 4 || snapshot.LastBusyWrite.Length != 4)
            throw new ArgumentException("Invalid WD1793 snapshot.", nameof(snapshot));
        _status = snapshot.Status; _track = snapshot.Track; _sector = snapshot.Sector; _data = snapshot.Data; _command = snapshot.Command;
        _drive = snapshot.Drive; _side = snapshot.Side; _transferIndex = snapshot.TransferIndex; _targetTrack = snapshot.TargetTrack;
        _targetHeadTrack = snapshot.TargetHeadTrack; _cyclesRemaining = snapshot.CyclesRemaining;
        _transfer = snapshot.Transfer is null ? null : (byte[])snapshot.Transfer.Clone(); _writing = snapshot.Writing;
        _transferStarted = snapshot.TransferStarted; _lastStepIn = snapshot.LastStepIn; _headLoaded = snapshot.HeadLoaded;
        _type2Status = snapshot.Type2Status; _motorOn = snapshot.MotorOn; _forceInterruptConditions = snapshot.ForceInterruptConditions;
        _completionPending = snapshot.CompletionPending;
        _indexPhaseCycles = snapshot.IndexPhaseCycles; _clock = snapshot.Clock; InterruptRequest = snapshot.InterruptRequest;
        if (snapshot.DoubleDensity is { } density) _doubleDensity = density;
        if (snapshot.ByteCycles is > 0 and { } byteCycles) _byteCycles = byteCycles;
        Array.Copy(snapshot.HeadTracks, _headTracks, 4);
        Array.Copy(snapshot.LastBusyClock, _lastBusyClock, 4); Array.Copy(snapshot.LastBusyWrite, _lastBusyWrite, 4);
        _pendingMedia.Clear();
    }
    public bool Drq => (_status & DataRequest) != 0;
    /// <summary>Physical, zero-based track of the selected drive head.</summary>
    public int HeadTrack => _headTracks[_drive];

    /// <summary>Synchronizes a head moved by an external stepper controller.</summary>
    public void SetHeadTrack(int track)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(track);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(track, byte.MaxValue);
        _headTracks[_drive] = track;
    }
    public bool MotorOn
    {
        get => _motorOn;
        set
        {
            var wasReady = IsReady;
            _motorOn = value;
            if (!value) _indexPhaseCycles = 0;
            HandleReadyTransition(wasReady, IsReady);
        }
    }
    public int SelectedSide
    {
        get => _side;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1);
            if (_side != value && (_status & Busy) != 0) AbortActiveCommand();
            _side = value;
        }
    }
    public int SelectedDrive
    {
        get => _drive;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, _drives.Length);
            var wasReady = IsReady;
            if (_drive != value)
            {
                _indexPhaseCycles = 0;
                if ((_status & Busy) != 0) AbortActiveCommand();
            }
            _drive = value;
            HandleReadyTransition(wasReady, IsReady);
        }
    }

    public void Insert(int drive, IDiskImage image)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _drives.Length);
        ArgumentNullException.ThrowIfNull(image);
        var wasReady = drive == _drive && IsReady;
        var mediaChanged = wasReady && !ReferenceEquals(_drives[drive], image);
        _drives[drive] = image;
        if (drive == _drive)
        {
            if (!wasReady || mediaChanged) _indexPhaseCycles = 0;
            if (mediaChanged && (_status & Busy) != 0) AbortActiveCommand();
            HandleReadyTransition(wasReady, IsReady);
        }
    }

    /// <summary>Zmiana nośnika z innego wątku niż emulacja; zastosowana na początku najbliższego <see cref="Advance"/>.</summary>
    public void QueueMedia(int drive, IDiskImage? image)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _drives.Length);
        _pendingMedia.Enqueue((drive, image));
    }

    /// <summary>Aktywność napędu dla lampki: ostatnie polecenie zajmujące kontroler jest wygaszane po ok. 1/8 s czasu CPU.</summary>
    public DriveActivity GetActivity(int drive)
    {
        if (Volatile.Read(ref _clock) - Volatile.Read(ref _lastBusyClock[drive]) >= _cpuClockHz / 8) return DriveActivity.Idle;
        return Volatile.Read(ref _lastBusyWrite[drive]) ? DriveActivity.Write : DriveActivity.Read;
    }

    public void Eject(int drive)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _drives.Length);
        var wasReady = drive == _drive && IsReady;
        _drives[drive] = null;
        if (drive == _drive)
        {
            _indexPhaseCycles = 0;
            HandleReadyTransition(wasReady, IsReady);
        }
    }

    public byte Peek(ushort port) => (port & 3) switch
    {
        0 => ReadStatus(clearInterrupt: false), 1 => _track, 2 => _sector,
        _ => Drq && _transfer is not null && !_writing && _transferIndex < _transfer.Length ? _transfer[_transferIndex] : _data
    };

    public byte In(ushort port) => (port & 3) switch
    {
        0 => ReadStatus(), 1 => _track, 2 => _sector, 3 => ReadData(),
        _ => 0xFF
    };

    public void Out(ushort port, byte value)
    {
        switch (port & 3)
        {
            case 0: StartCommand(value); break;
            case 1 when (_status & Busy) == 0: _track = value; break;
            case 2 when (_status & Busy) == 0: _sector = value; break;
            case 3: WriteData(value); break;
        }
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0) return;
        while (_pendingMedia.TryDequeue(out var change))
        {
            if (change.Image is null) Eject(change.Drive);
            else Insert(change.Drive, change.Image);
        }
        Volatile.Write(ref _clock, _clock + cycles);
        if ((_status & Busy) != 0)
        {
            Volatile.Write(ref _lastBusyWrite[_drive], _writing);
            Volatile.Write(ref _lastBusyClock[_drive], _clock);
        }
        var indexPulse = false;
        if (IsReady)
        {
            var phaseRemainder = cycles % _indexCyclesPerRevolution;
            var cyclesToIndex = _indexCyclesPerRevolution - _indexPhaseCycles;
            indexPulse = cycles >= cyclesToIndex;
            _indexPhaseCycles = phaseRemainder >= cyclesToIndex
                ? phaseRemainder - cyclesToIndex
                : _indexPhaseCycles + phaseRemainder;
        }
        else _indexPhaseCycles = 0;

        if (indexPulse && (_forceInterruptConditions & 0x04) != 0)
        {
            _forceInterruptConditions = 0;
            InterruptRequest = true;
        }

        if ((_status & Busy) == 0 || _cyclesRemaining == 0) return;
        var elapsed = cycles;
        while ((_status & Busy) != 0 && _cyclesRemaining > 0 && elapsed >= _cyclesRemaining)
        {
            elapsed -= _cyclesRemaining;
            _cyclesRemaining = 0;
            if (_completionPending)
            {
                _completionPending = false;
                CompleteCommand();
            }
            else if (_transferStarted)
            {
                if (Drq)
                {
                    var bytesRemaining = _transfer!.Length - _transferIndex;
                    var lostBytes = (int)(Math.Min((long)bytesRemaining - 1, elapsed / _byteCycles) + 1);
                    _status |= LostData;
                    if (_writing)
                    {
                        Array.Clear(_transfer, _transferIndex, lostBytes);
                        _data = 0;
                    }
                    _transferIndex += lostBytes;
                    elapsed -= (long)(lostBytes - 1) * _byteCycles;
                    if (_transferIndex == _transfer.Length)
                    {
                        _status &= unchecked((byte)~DataRequest);
                        if (_writing) CommitWriteSector();
                        else ContinueMultipleRecord();
                    }
                    else _cyclesRemaining = _byteCycles - elapsed;
                }
                else { _status |= DataRequest; _cyclesRemaining = _byteCycles; }
            }
            else if ((_command & 0x80) == 0) FinishSeek();
            else if ((_command & 0xE0) == 0x80) BeginRead();
            else if ((_command & 0xE0) == 0xA0) BeginWrite();
            else if ((_command & 0xE0) == 0xC0) BeginReadAddress();
        }
        if ((_status & Busy) != 0 && _cyclesRemaining > 0) _cyclesRemaining -= elapsed;
    }

    public void Reset()
    {
        _status = _track = _data = _command = 0; _sector = 1; _drive = _side = _transferIndex = 0;
        _motorOn = true;
        Array.Clear(_headTracks);
        _targetTrack = _targetHeadTrack = 0;
        _cyclesRemaining = 0;
        _transfer = null; _writing = _transferStarted = false; InterruptRequest = false;
        _lastStepIn = _type2Status = false;
        _completionPending = false;
        _headLoaded = false;
        _forceInterruptConditions = 0;
        _indexPhaseCycles = 0;
    }

    private byte ReadStatus(bool clearInterrupt = true)
    {
        var status = _status;
        if (!IsReady) status |= NotReady;
        else status &= unchecked((byte)~NotReady);
        if (!_type2Status)
        {
            if (_headTracks[_drive] == 0) status |= TrackZero;
            if (IsReady && _indexPhaseCycles < _indexPulseCycles) status |= Index;
            if (_headLoaded) status |= HeadLoadedOrWriteFault;
            else status &= unchecked((byte)~HeadLoadedOrWriteFault);
            if (IsReady && _drives[_drive] is { IsWritable: false }) status |= WriteProtect;
        }
        if (_wd1770Status)
        {
            // WD1770 status bits 7 and 5 report motor and spin-up, per the WD1770 data sheet.
            status &= unchecked((byte)~NotReady);
            if (_motorOn) status |= NotReady;
            if (!_type2Status)
            {
                status &= unchecked((byte)~HeadLoadedOrWriteFault);
                if (_motorOn && (status & Busy) == 0) status |= HeadLoadedOrWriteFault;
            }
        }
        if (clearInterrupt) InterruptRequest = false;
        return status;
    }

    private byte ReadData()
    {
        if (!Drq || _transfer is null || _writing) return _data;
        _data = _transfer[_transferIndex++];
        _status &= unchecked((byte)~DataRequest);
        if (_transferIndex == _transfer.Length)
        {
            if (_delayedSectorCompletion && (_command & 0x10) == 0)
            {
                // The CRC follows the data field before INTRQ is asserted.
                DelaySectorCompletion();
            }
            else ContinueMultipleRecord();
        }
        else _cyclesRemaining = _byteCycles;
        return _data;
    }

    private void WriteData(byte value)
    {
        _data = value;
        if (!Drq || _transfer is null || !_writing) return;
        _transfer[_transferIndex++] = value;
        _status &= unchecked((byte)~DataRequest);
        if (_transferIndex == _transfer.Length)
            CommitWriteSector();
        else _cyclesRemaining = _byteCycles;
    }

    private void StartCommand(byte command)
    {
        if ((_status & Busy) != 0 && (command & 0xF0) != 0xD0) return;

        _command = command;
        _completionPending = false;
        if ((command & 0xF0) == 0xD0)
        {
            _forceInterruptConditions = (command & 0x08) != 0 ? (byte)0 : (byte)(command & 0x07);
            if ((_status & Busy) != 0) _status &= unchecked((byte)~(Busy | DataRequest));
            else { _status = 0; _type2Status = false; }
            _transfer = null;
            _transferIndex = 0; _cyclesRemaining = 0;
            _writing = _transferStarted = false;
            InterruptRequest = (command & 0x08) != 0;
            return;
        }

        _type2Status = (command & 0xC0) == 0x80 || (command & 0xE0) == 0xC0;
        _headLoaded = _type2Status || (command & 0x08) != 0;
        _forceInterruptConditions = 0;
        _status = Busy;
        InterruptRequest = false;
        _transfer = null; _transferIndex = 0; _writing = _transferStarted = false; _cyclesRemaining = 0;
        if ((command & 0xF0) == 0x00)
        {
            _targetTrack = 0;
            _targetHeadTrack = 0;
            _lastStepIn = false;
            _cyclesRemaining = GetSeekCycles(_headTracks[_drive], command);
            return;
        }
        if ((command & 0xF0) == 0x10)
        {
            _targetTrack = _data;
            if (_targetTrack != _track) _lastStepIn = _targetTrack > _track;
            var trackDelta = _targetTrack - _track;
            var maxTrack = _drives[_drive]?.Tracks - 1 ?? byte.MaxValue;
            _targetHeadTrack = Math.Clamp(_headTracks[_drive] + trackDelta, 0, Math.Min(maxTrack, byte.MaxValue));
            _cyclesRemaining = GetSeekCycles(Math.Abs(trackDelta), command);
            return;
        }
        if ((command & 0xE0) == 0x20 || (command & 0xE0) == 0x40 || (command & 0xE0) == 0x60)
        {
            if ((command & 0xE0) == 0x40) _lastStepIn = true;
            else if ((command & 0xE0) == 0x60) _lastStepIn = false;
            var limit = _drives[_drive]?.Tracks - 1 ?? byte.MaxValue;
            _targetHeadTrack = Math.Clamp(_headTracks[_drive] + (_lastStepIn ? 1 : -1), 0, Math.Min(limit, byte.MaxValue));
            _targetTrack = _targetHeadTrack;
            _cyclesRemaining = GetStepCycles(command);
            return;
        }
        if ((command & 0xE0) == 0x80)
        {
            _cyclesRemaining = (long)_commandCycles + ((command & 0x04) != 0 ? _headLoadDelayCycles : 0);
            return;
        }
        if ((command & 0xE0) == 0xA0)
        {
            _writing = true;
            _cyclesRemaining = (long)_commandCycles + ((command & 0x04) != 0 ? _headLoadDelayCycles : 0);
            return;
        }
        if ((command & 0xE0) == 0xC0)
        {
            _cyclesRemaining = (long)_commandCycles + ((command & 0x04) != 0 ? _headLoadDelayCycles : 0);
            return;
        }
        FailRecordNotFound();
    }

    private void FinishSeek()
    {
        _headTracks[_drive] = _targetHeadTrack;
        if ((_command & 0xF0) == 0x00) _track = 0;
        else if ((_command & 0xF0) == 0x10) _track = (byte)_targetTrack;
        else if (((_command & 0xE0) is 0x20 or 0x40 or 0x60) && (_command & 0x10) != 0) _track = (byte)_targetHeadTrack;
        if ((_command & 0x04) != 0)
        {
            var image = _drives[_drive];
            if (image is null || _targetHeadTrack != _track || (uint)_targetHeadTrack >= image.Tracks || HeadSide >= image.Sides)
                _status |= RecordNotFoundOrSeekError;
        }
        CompleteCommand();
    }

    private void BeginRead()
    {
        var image = _drives[_drive];
        if (!IsReady || image is null || _headTracks[_drive] != _track || (uint)_track >= image.Tracks
            || HeadSide >= image.Sides || _sector < image.FirstSector || _sector >= image.FirstSector + image.GetSectorCount(_track, HeadSide))
        {
            FailRecordNotFound();
            return;
        }
        if (!HasMatchingSide(image)) { FailRecordNotFound(); return; }
        try
        {
            _transfer = image.ReadSector(_track, HeadSide, _sector).ToArray();
            _transferIndex = 0;
            _transferStarted = true;
            _status |= DataRequest;
            if (RecordTypeStatus is { } recordType) _status |= (byte)(recordType(image, _track, HeadSide, _sector) & 0x60);
            _cyclesRemaining = _byteCycles;
        }
        catch (ArgumentOutOfRangeException) { FailRecordNotFound(); }
    }

    private void BeginWrite()
    {
        var image = _drives[_drive];
        if (!IsReady || image is null) { FailRecordNotFound(); return; }
        if (_headTracks[_drive] != _track || (uint)_track >= image.Tracks || HeadSide >= image.Sides || _sector < image.FirstSector || _sector >= image.FirstSector + image.GetSectorCount(_track, HeadSide)
            || !HasMatchingSide(image))
        {
            FailRecordNotFound();
            return;
        }
        _transfer = new byte[image.GetSectorSize(_track, HeadSide, _sector)]; _transferIndex = 0; _status |= DataRequest;
        if (!image.IsWritable) { _status |= WriteProtect; CompleteCommand(); return; }
        _transferStarted = true;
        _cyclesRemaining = _byteCycles;
    }

    private void BeginReadAddress()
    {
        var image = _drives[_drive];
        var headTrack = _headTracks[_drive];
        if (!IsReady || image is null || (uint)headTrack >= image.Tracks || headTrack > byte.MaxValue || HeadSide >= image.Sides
            || image.GetSectorCount(headTrack, HeadSide) is <= 0 or > byte.MaxValue)
        {
            FailRecordNotFound();
            return;
        }

        int sectorCount = image.GetSectorCount(headTrack, HeadSide);
        var sectorOffset = (int)((UInt128)(ulong)_indexPhaseCycles * (uint)sectorCount / (ulong)_indexCyclesPerRevolution);
        var sector = (byte)Math.Clamp(sectorOffset + image.FirstSector, image.FirstSector, image.FirstSector + sectorCount - 1);
        int sectorSizeCode = image.GetSectorSize(headTrack, HeadSide, sector) switch { 128 => 0, 256 => 1, 512 => 2, 1024 => 3, _ => -1 };
        if (sectorSizeCode < 0) { FailRecordNotFound(); return; }
        _transfer = [(byte)headTrack, (byte)HeadSide, sector, (byte)sectorSizeCode, 0, 0];
        Span<byte> crcInput = stackalloc byte[8];
        var crcLength = 0;
        if (_doubleDensity)
        {
            crcInput[crcLength++] = 0xA1;
            crcInput[crcLength++] = 0xA1;
            crcInput[crcLength++] = 0xA1;
        }
        crcInput[crcLength++] = 0xFE;
        _transfer.AsSpan(0, 4).CopyTo(crcInput[crcLength..]);
        crcLength += 4;
        var crc = ComputeCrc16(crcInput[..crcLength]);
        _transfer[4] = (byte)(crc >> 8);
        _transfer[5] = (byte)crc;
        _sector = sector;
        _transferIndex = 0;
        _transferStarted = true;
        _status |= DataRequest;
        _cyclesRemaining = _byteCycles;
    }

    private static ushort ComputeCrc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var value in data)
        {
            crc ^= (ushort)(value << 8);
            for (var bit = 0; bit < 8; bit++)
                crc = (ushort)((crc & 0x8000) != 0 ? (crc << 1) ^ 0x1021 : crc << 1);
        }
        return crc;
    }

    private void ContinueMultipleRecord()
    {
        var image = _drives[_drive];
        if ((_command & 0x10) == 0 || image is null || _sector >= image.FirstSector + image.GetSectorCount(_track, HeadSide) - 1 || _sector == byte.MaxValue)
        {
            if ((_command & 0x10) != 0 && _sector < byte.MaxValue) _sector++;
            CompleteCommand();
            return;
        }

        _sector++;
        _transferIndex = 0;
        if (_writing)
        {
            _transfer = new byte[image.GetSectorSize(_track, HeadSide, _sector)];
        }
        else
        {
            try { _transfer = image.ReadSector(_track, HeadSide, _sector).ToArray(); }
            catch (ArgumentOutOfRangeException) { FailRecordNotFound(); return; }
        }
        _cyclesRemaining = _byteCycles;
    }

    private void FailRecordNotFound()
    {
        _status = RecordNotFoundOrSeekError;
        InterruptRequest = true;
        _transfer = null;
        _transferStarted = false;
    }

    private bool HasMatchingSide(IDiskImage image) =>
        HeadSide < image.Sides && ((_command & 0x02) == 0 || ((_command >> 3) & 1) == HeadSide);

    private long GetStepCycles(byte command)
    {
        var milliseconds = (command & 0x03) switch { 0 => 6, 1 => 12, 2 => 20, _ => 30 };
        return MillisecondsToCycles(_cpuClockHz, milliseconds);
    }

    private static long MillisecondsToCycles(long cpuClockHz, int milliseconds)
    {
        var cycles = (UInt128)(ulong)cpuClockHz * (uint)milliseconds / 1000;
        return cycles > long.MaxValue ? long.MaxValue : Math.Max(1, (long)cycles);
    }

    private long GetSeekCycles(int steps, byte command)
    {
        var cyclesPerStep = GetStepCycles(command);
        if (steps > (long.MaxValue - _commandCycles) / cyclesPerStep) return long.MaxValue;
        return Math.Max(_commandCycles, steps * cyclesPerStep);
    }

    private void CommitWriteSector()
    {
        try
        {
            _drives[_drive]!.WriteSector(_track, HeadSide, _sector, _transfer!);
            if (_delayedSectorCompletion && (_command & 0x10) == 0) DelaySectorCompletion();
            else ContinueMultipleRecord();
        }
        catch (ArgumentOutOfRangeException) { FailRecordNotFound(); }
        catch (InvalidOperationException) { _status |= WriteProtect; CompleteCommand(); }
        catch (IOException) { _status |= HeadLoadedOrWriteFault; CompleteCommand(); }
        catch (UnauthorizedAccessException) { _status |= HeadLoadedOrWriteFault; CompleteCommand(); }
    }

    private void HandleReadyTransition(bool wasReady, bool isReady)
    {
        if (wasReady && !isReady && (_status & Busy) != 0)
            AbortActiveCommand();

        if ((!wasReady && isReady && (_forceInterruptConditions & 0x01) != 0)
            || (wasReady && !isReady && (_forceInterruptConditions & 0x02) != 0))
        {
            _forceInterruptConditions = 0;
            InterruptRequest = true;
        }
    }

    private bool IsReady => _motorOn && _drives[_drive] is not null;

    // Napęd jednostronny ma jedną głowicę i ignoruje linię SIDE SELECT (jak MAME floppy ss_w przy sides==1);
    // np. ROM Kaypro II 81-149c pisze 0x81 na port 1Ch (bit 2 = 0 -> "strona 1"), a czyta dysk SS.
    private int HeadSide => _drives[_drive] is { Sides: 1 } ? 0 : _side;

    private void AbortActiveCommand()
    {
        _status &= unchecked((byte)~(Busy | DataRequest));
        _transfer = null;
        _transferIndex = 0; _cyclesRemaining = 0;
        _writing = _transferStarted = false;
        _completionPending = false;
        InterruptRequest = true;
    }

    private void DelaySectorCompletion()
    {
        _transfer = null;
        _transferStarted = false;
        _completionPending = true;
        _cyclesRemaining = 2L * _byteCycles;
    }

    private void CompleteCommand()
    {
        _status &= unchecked((byte)~(Busy | DataRequest));
        _transfer = null; _cyclesRemaining = 0; _writing = false;
        _transferStarted = false;
        InterruptRequest = true;
    }
}
