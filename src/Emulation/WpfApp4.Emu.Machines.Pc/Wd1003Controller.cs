using System.Collections.Concurrent;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>AT fixed-disk task-file ports with 16-bit PIO data transfers.</summary>
// perf-reviewed 2026-12-03: In/Out/InWord/OutWord/Advance bez alokacji (sektor na stosie przez stackalloc, bufor słów w polu, zdarzenia
// tylko z podpiętym subskrybentem); kolejka nośnika sprawdzana przez IsEmpty, więc pusta kolejka nie kosztuje dequeue.
// 2026-12-03: pętla kolejki wydzielona do ApplyPendingMedia (Advance wywołuje ją tak samo; pusta kolejka = jeden IsEmpty).
// Brak pomiaru przed/po (klasa nowa w tym module).
// perf-reviewed 2026-12-22: T30 idle AtBus Release 389.5/323.6/392.5 -> 409.3/337.4/416.5 ms, 0 B (best of five).
public sealed class Wd1003Controller(Action? requestIrq14 = null, bool timedDrives = false, long cpuClockHz = 6_000_000) : IPortMapped, IHardDiskController
{
    private const ushort DataPort = 0x1F0;
    private const byte Bsy = 0x80, Drdy = 0x40, Dsc = 0x10, Drq = 0x08, Err = 0x01, Ready = Drdy | Dsc;
    private const int WordsPerSector = RawHardDiskImage.SectorSize / 2;
    private readonly ushort[] _buffer = new ushort[WordsPerSector];
    private readonly ConcurrentQueue<(int Drive, IHardDiskImage? Image)> _pendingMedia = new();
    // Dwa napędy na jednym kontrolerze (master/slave, bit 4 rejestru 1F6). Pola poniżej dotyczą napędu wybranego w _driveHead.
    private readonly IHardDiskImage?[] _disks = new IHardDiskImage?[2];
    private readonly int[] _driveHeads = [4, 4], _driveSectorsPerTrack = [17, 17];
    private int Selected => (_driveHead >> 4) & 1;
    private IHardDiskImage? _disk => _disks[Selected];
    private int _heads { get => _driveHeads[Selected]; set => _driveHeads[Selected] = value; }
    private int _sectorsPerTrack { get => _driveSectorsPerTrack[Selected]; set => _driveSectorsPerTrack[Selected] = value; }
    private byte _error, _features, _sectorCount, _sectorNumber, _cylinderLow, _cylinderHigh, _driveHead = 0xA0, _status = Drdy, _control;
    private int _wordIndex, _sectorsRemaining;
    private ushort _readWord;
    private byte? _writeLow;
    private bool _byteReadPending;
    private Phase _phase;
    private long _clock;
    private readonly long[] _lastActivityAt = [long.MinValue / 2, long.MinValue / 2];
    private readonly bool[] _lastWasWrite = new bool[2];
    // Odczyt wielosektorowy: po ostatnim słowie sektora kontroler jest zajęty (BSY), zanim da DRQ i IRQ14 dla
    // następnego. BIOS AT (F000:2DCD) po REP INSW sprawdza właśnie BSY w statusie: bez niego kończy po 1 sektorze.
    private const long NextSectorDelayCycles = 2_000;
    private long _nextSectorReadyAt = -1;
    // Opóźnienie liczone od końca instrukcji (REP INSW), a nie od stale _clock w trakcie instrukcji.
    private bool _sectorDelayArmPending;
    private readonly int[] _headCylinders = new int[2];
    private bool _timedTransferPending;
    private long _pendingDelay;

    private enum Phase { Idle, Reading, Writing, Identifying }

    public string Name => "WD1003-compatible AT fixed-disk controller";
    /// <summary>Diagnostyczny ślad adresu CHS i LBA każdego sektora podanego do kontrolera.</summary>
    public event Action<Wd1003SectorAccess>? SectorRead;

    /// <summary>Diagnostyka: zapisy do portów kontrolera i odczyty statusu (port, wartość, true = zapis).</summary>
    public event Action<ushort, byte, bool>? PortAccess;

    public Wd1003ControllerState CaptureState()
    {
        ApplyPendingMedia();
        var disks = new Wd1003DiskIdentity?[2];
        for (var drive = 0; drive < disks.Length; drive++) disks[drive] = GetDiskIdentity(_disks[drive]);
        return new Wd1003ControllerState((ushort[])_buffer.Clone(), _error, _features, _sectorCount, _sectorNumber,
            _cylinderLow, _cylinderHigh, _driveHead, _status, _control, (int[])_driveHeads.Clone(),
            (int[])_driveSectorsPerTrack.Clone(), _wordIndex, _sectorsRemaining, _readWord,
            _writeLow, _byteReadPending, (int)_phase, _clock, (long[])_lastActivityAt.Clone(), (bool[])_lastWasWrite.Clone(),
            _nextSectorReadyAt, _sectorDelayArmPending, disks, (int[])_headCylinders.Clone(), _timedTransferPending, _pendingDelay);
    }

    public void RestoreState(Wd1003ControllerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ApplyPendingMedia();
        ValidateState(state, _disks);
        state.Buffer.CopyTo(_buffer, 0);
        _error = state.Error; _features = state.Features; _sectorCount = state.SectorCount; _sectorNumber = state.SectorNumber;
        _cylinderLow = state.CylinderLow; _cylinderHigh = state.CylinderHigh; _driveHead = state.DriveHead;
        _status = state.Status; _control = state.Control; _wordIndex = state.WordIndex; _sectorsRemaining = state.SectorsRemaining;
        _readWord = state.ReadWord; _writeLow = state.WriteLow; _byteReadPending = state.ByteReadPending;
        _phase = (Phase)state.Phase; _clock = state.Clock;
        state.DriveHeads.CopyTo(_driveHeads, 0); state.DriveSectorsPerTrack.CopyTo(_driveSectorsPerTrack, 0);
        state.LastActivityAt.CopyTo(_lastActivityAt, 0); state.LastWasWrite.CopyTo(_lastWasWrite, 0);
        _nextSectorReadyAt = state.NextSectorReadyAt; _sectorDelayArmPending = state.SectorDelayArmPending;
        Array.Clear(_headCylinders);
        state.HeadCylinders?.CopyTo(_headCylinders, 0);
        _timedTransferPending = state.TimedTransferPending; _pendingDelay = state.PendingDelay;
    }

    public static void ValidateState(Wd1003ControllerState state, IReadOnlyList<IHardDiskImage?> disks)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(disks);
        if (state.Buffer is not { Length: WordsPerSector } || state.LastActivityAt is not { Length: 2 }
            || state.LastWasWrite is not { Length: 2 } || state.Disks is not { Length: 2 }
            || state.DriveHeads is not { Length: 2 } || state.DriveSectorsPerTrack is not { Length: 2 }
            || state.WordIndex is < 0 or > WordsPerSector || state.SectorsRemaining is < 0 or > 256
            || (uint)state.Phase > (uint)Phase.Identifying || state.Clock < 0 || state.NextSectorReadyAt < -1
            || (state.SectorDelayArmPending && (Phase)state.Phase != Phase.Reading && !state.TimedTransferPending)
            || state.HeadCylinders is { Length: not 2 } || state.PendingDelay < 0
            || state.HeadCylinders is { } cylinders && (cylinders[0] < 0 || cylinders[1] < 0)
            || state.TimedTransferPending && !state.SectorDelayArmPending && state.NextSectorReadyAt < 0
            || state.TimedTransferPending && (Phase)state.Phase is not (Phase.Reading or Phase.Writing))
            throw new InvalidDataException("WD1003 state is invalid.");
        if (disks.Count != 2) throw new InvalidDataException("WD1003 requires two disk slots.");
        if ((Phase)state.Phase != Phase.Idle && state.Disks[(state.DriveHead >> 4) & 1] is null)
            throw new InvalidDataException("WD1003 active transfer has no mounted disk image.");
        for (var drive = 0; drive < 2; drive++)
        {
            if (state.DriveHeads[drive] is < 1 or > 16 || state.DriveSectorsPerTrack[drive] is < 0 or > 255)
                throw new InvalidDataException("WD1003 drive parameters are invalid.");
            var current = GetDiskIdentity(disks[drive]);
            if (!SameDisk(state.Disks[drive], current))
                throw new InvalidDataException("WD1003 state does not match the mounted disk images.");
        }
    }

    public void ValidateState(Wd1003ControllerState state)
    {
        ApplyPendingMedia();
        ValidateState(state, _disks);
    }

    private static bool SameDisk(Wd1003DiskIdentity? saved, Wd1003DiskIdentity? current) => saved is null
        ? current is null
        : current is not null && saved.Cylinders == current.Cylinders && saved.Heads == current.Heads
            && saved.SectorsPerTrack == current.SectorsPerTrack && saved.TotalSectors == current.TotalSectors
            && saved.IsWritable == current.IsWritable
            && string.Equals(saved.Path, current.Path, StringComparison.OrdinalIgnoreCase)
            && saved.Length == current.Length && saved.LastWriteTimeUtcTicks == current.LastWriteTimeUtcTicks;

    private static Wd1003DiskIdentity? GetDiskIdentity(IHardDiskImage? disk)
    {
        if (disk is null) return null;
        if (disk is not RawHardDiskImage raw)
            throw new NotSupportedException("WD1003 save states require raw disk images with a verifiable file identity.");
        var file = new FileInfo(raw.FilePath);
        return new Wd1003DiskIdentity(disk.Cylinders, disk.Heads, disk.SectorsPerTrack, disk.TotalSectors,
            disk.IsWritable, raw.FilePath, file.Length, file.LastWriteTimeUtc.Ticks);
    }
    public IReadOnlyList<PortRange> Ports { get; } = [new(0x1F0, 0x1F7), new(0x3F6, 0x3F6)];
    public DriveActivity Activity => GetActivity(0) != DriveActivity.Idle ? GetActivity(0) : GetActivity(1);
    public DriveActivity GetActivity() => Activity;

    /// <summary>Lampka wskazanego napędu: tylko napęd, do którego ostatnio sięgał kontroler (bit 4 rejestru 1F6).</summary>
    public DriveActivity GetActivity(int drive) => _clock - _lastActivityAt[drive & 1] < 750_000 ? (_lastWasWrite[drive & 1] ? DriveActivity.Write : DriveActivity.Read) : DriveActivity.Idle;

    public void QueueMedia(IHardDiskImage? image) => QueueMedia(0, image);

    /// <summary>Nośnik dla napędu 0 (C:) albo 1 (D:); podpinany przy najbliższym <see cref="Advance"/>.</summary>
    public void QueueMedia(int drive, IHardDiskImage? image) => _pendingMedia.Enqueue((drive & 1, image));

    /// <summary>Podpina kolejkę nośników; poprzedni obraz zamykany jest tu (zapis i zwolnienie pliku). Wywoływane z Advance albo z wątku sesji pod jej blokadą, gdy emulacja stoi.</summary>
    public void ApplyPendingMedia()
    {
        while (!_pendingMedia.IsEmpty && _pendingMedia.TryDequeue(out var media))
        {
            var (drive, image) = media;
            var previous = _disks[drive];
            _disks[drive] = image;
            _headCylinders[drive] = 0;
            _phase = Phase.Idle;
            _timedTransferPending = false; _pendingDelay = 0;
            _nextSectorReadyAt = -1; _sectorDelayArmPending = false;
            _status = _disk is null ? (byte)0 : Ready;
            _driveHeads[drive] = image?.Heads ?? 4;
            _driveSectorsPerTrack[drive] = image?.SectorsPerTrack ?? 17;
            if (!ReferenceEquals(previous, image)) previous?.Dispose();
        }
    }

    public void Advance(long cycles)
    {
        ApplyPendingMedia();
        _clock += Math.Max(0, cycles);
        if (_sectorDelayArmPending) { _sectorDelayArmPending = false; _nextSectorReadyAt = _clock + (_timedTransferPending ? _pendingDelay : NextSectorDelayCycles); }
        if (_nextSectorReadyAt >= 0 && _clock >= _nextSectorReadyAt)
        {
            _nextSectorReadyAt = -1;
            if (_timedTransferPending)
            {
                _timedTransferPending = false;
                CompleteTimedTransfer();
            }
            else if (_phase == Phase.Reading) { _status = Ready | Drq; RaiseIrq(); }
        }
    }

    private void CompleteTimedTransfer()
    {
        if (_phase == Phase.Writing) CompleteSector(write: true, timedReady: true);
        else if (_phase == Phase.Reading)
        {
            if (!LoadSector()) Fail(0x10);
            else { _status = Ready | Drq; RaiseIrq(); }
        }
    }

    public byte In(ushort port) => port switch
    {
        0x1F0 => ReadDataByteLow(),
        0x1F1 when _byteReadPending => ReadDataByteHigh(),
        0x1F1 when _phase is Phase.Reading or Phase.Identifying => (byte)(_readWord >> 8),
        0x1F1 => _error,
        // An empty slot has no task file: the BIOS write/read-back probe (0x55/0xAA) must fail, else it reports "Unknown device".
        0x1F2 or 0x1F3 or 0x1F4 or 0x1F5 when _disk is null => 0,
        0x1F2 => _sectorCount,
        0x1F3 => _sectorNumber,
        0x1F4 => _cylinderLow,
        0x1F5 => _cylinderHigh,
        0x1F6 => _driveHead,
        0x1F7 => ReadStatus(clearIrq: true),
        0x3F6 => ReadStatus(clearIrq: false),
        _ => 0xFF
    };

    public void Out(ushort port, byte value)
    {
        PortAccess?.Invoke(port, value, true);
        switch (port)
        {
            case 0x1F0: WriteDataLow(value); break;
            case 0x1F1 when _phase == Phase.Writing: WriteDataHigh(value); break;
            case 0x1F1: _features = value; break;
            case 0x1F2: _sectorCount = value; break;
            case 0x1F3: _sectorNumber = value; break;
            case 0x1F4: _cylinderLow = value; break;
            case 0x1F5: _cylinderHigh = value; break;
            case 0x1F6:
                _driveHead = value;
                if (_phase == Phase.Idle) _status = _disk is null ? (byte)0 : (byte)(Drdy | Dsc);
                break;
            case 0x1F7: ExecuteCommand(value); break;
            case 0x3F6:
                _control = value;
                if ((value & 4) != 0) Reset();
                break;
        }
    }

    public ushort InWord(ushort port) => port == DataPort ? ReadDataWord() : (ushort)(In(port) | (In(unchecked((ushort)(port + 1))) << 8));

    public void OutWord(ushort port, ushort value)
    {
        if (port == DataPort) { WriteDataWord(value); return; }
        Out(port, (byte)value); Out(unchecked((ushort)(port + 1)), (byte)(value >> 8));
    }

    public void Reset()
    {
        // Po resecie kontroler zgłasza diagnostykę OK: rejestr błędów = 01h (BIOS AT sprawdza to w DISK_RESET, inaczej BAD_RESET).
        _phase = Phase.Idle; _status = _disk is null ? (byte)0 : (byte)(Drdy | Dsc); _error = 0x01;
        _sectorCount = _sectorNumber = 1; _cylinderLow = _cylinderHigh = 0; _driveHead = 0xA0;
        _wordIndex = _sectorsRemaining = 0; _writeLow = null; _byteReadPending = false; _nextSectorReadyAt = -1; _sectorDelayArmPending = false;
        _timedTransferPending = false; _pendingDelay = 0;
        Array.Clear(_headCylinders);
    }

    private byte ReadStatus(bool clearIrq)
    {
        _ = clearIrq;
        PortAccess?.Invoke(clearIrq ? (ushort)0x1F7 : (ushort)0x3F6, _status, false);
        return _status;
    }

    private ushort ReadDataWord()
    {
        if (_phase is not (Phase.Reading or Phase.Identifying) || (_status & Drq) == 0 || _wordIndex >= WordsPerSector) return 0;
        _readWord = _buffer[_wordIndex++];
        if (_wordIndex == WordsPerSector && _phase == Phase.Reading) CompleteSector(write: false);
        else if (_wordIndex == WordsPerSector && _phase == Phase.Identifying) { _phase = Phase.Idle; _status = Ready; }
        return _readWord;
    }

    private byte ReadDataByteLow()
    {
        if ((_status & Drq) == 0) return 0;
        var value = ReadDataWord();
        _byteReadPending = true;
        return (byte)value;
    }

    private byte ReadDataByteHigh()
    {
        _byteReadPending = false;
        return (byte)(_readWord >> 8);
    }

    private void WriteDataLow(byte value)
    {
        if (_phase != Phase.Writing || (_status & Drq) == 0) return;
        _writeLow = value;
    }

    private void WriteDataHigh(byte value)
    {
        if (_phase != Phase.Writing || _writeLow is not { } low) return;
        WriteDataWord((ushort)(low | (value << 8)));
        _writeLow = null;
    }

    private void WriteDataWord(ushort value)
    {
        if (_phase != Phase.Writing || (_status & Drq) == 0 || _wordIndex >= WordsPerSector) return;
        _buffer[_wordIndex++] = value;
        if (_wordIndex == WordsPerSector) CompleteSector(write: true);
    }

    private void ExecuteCommand(byte command)
    {
        _error = 0;
        _nextSectorReadyAt = -1;
        _sectorDelayArmPending = false;
        _timedTransferPending = false; _pendingDelay = 0;
        switch (command)
        {
            case 0x20 or 0x21: BeginRead(); break;
            case 0x30 or 0x31: BeginWrite(); break;
            case 0x40 or 0x41: VerifySectors(); break;
            case 0x91: SetParameters(); break;
            case >= 0x10 and <= 0x1F or >= 0x70 and <= 0x7F: _phase = Phase.Idle; _status = _disk is null ? (byte)0 : (byte)(Drdy | Dsc); RaiseIrq(); break;
            case 0x90: _phase = Phase.Idle; _status = _disk is null ? (byte)(Drdy | Err) : (byte)(Drdy | Dsc); _error = 0x01; RaiseIrq(); break;
            case 0xEC: BeginIdentify(); break;
            default: Fail(0x04); break;
        }
    }

    private void BeginRead()
    {
        Touch(write: false);
        _sectorsRemaining = _sectorCount == 0 ? 256 : _sectorCount;
        if (timedDrives)
        {
            if (!IsValidAddress()) { Fail(0x10); return; }
            _phase = Phase.Reading; ScheduleTimedTransfer(); return;
        }
        if (!LoadSector()) { Fail(0x10); return; }
        _phase = Phase.Reading; _status = Ready | Drq; RaiseIrq();
    }

    private void VerifySectors()
    {
        Touch(write: false);
        var count = _sectorCount == 0 ? 256 : _sectorCount;
        if (!TryGetLba(out var lba) || lba + count > _disk!.TotalSectors) { Fail(0x10); return; }
        _phase = Phase.Idle; _status = Ready; RaiseIrq();
    }

    private void BeginWrite()
    {
        Touch(write: true);
        if (_disk is not { IsWritable: true } || !IsValidAddress()) { Fail(_disk is null ? (byte)0x10 : (byte)0x04); return; }
        _sectorsRemaining = _sectorCount == 0 ? 256 : _sectorCount;
        _phase = Phase.Writing; _wordIndex = 0; _writeLow = null; _status = Ready | Drq; RaiseIrq();
    }

    private void BeginIdentify()
    {
        if (_disk is null) { Fail(0x04); return; }
        Array.Clear(_buffer);
        _buffer[1] = (ushort)_disk.Cylinders; _buffer[3] = (ushort)_disk.Heads; _buffer[5] = RawHardDiskImage.SectorSize; _buffer[6] = (ushort)_disk.SectorsPerTrack;
        WriteIdentifyString(27, "WPFAPP AT FIXED DISK                ");
        _buffer[49] = 0x0200;
        var total = (uint)Math.Min(_disk.TotalSectors, uint.MaxValue);
        _buffer[60] = (ushort)total; _buffer[61] = (ushort)(total >> 16);
        _wordIndex = 0; _phase = Phase.Identifying; _status = Ready | Drq; Touch(write: false); RaiseIrq();
    }

    private void SetParameters()
    {
        _heads = (_driveHead & 0x0F) + 1;
        _sectorsPerTrack = _sectorCount;
        _phase = Phase.Idle; _status = _disk is null ? (byte)0 : Ready; RaiseIrq();
    }

    private bool LoadSector()
    {
        if (_disk is null || !TryGetLba(out var lba) || lba >= _disk.TotalSectors) return false;
        SectorRead?.Invoke(new Wd1003SectorAccess(_driveHead, _cylinderHigh, _cylinderLow, _sectorNumber, lba));
        Span<byte> bytes = stackalloc byte[RawHardDiskImage.SectorSize];
        _disk.ReadSector(lba, bytes);
        for (var i = 0; i < WordsPerSector; i++) _buffer[i] = (ushort)(bytes[i * 2] | (bytes[i * 2 + 1] << 8));
        _wordIndex = 0;
        return true;
    }

    private bool TryGetLba(out long lba)
    {
        lba = -1;
        if (_disk is null) return false;
        if ((_driveHead & 0x40) != 0)
        {
            lba = (long)_sectorNumber | ((long)_cylinderLow << 8) | ((long)_cylinderHigh << 16) | ((long)(_driveHead & 0x0F) << 24);
            return lba >= 0;
        }
        var cylinder = _cylinderLow | (_cylinderHigh << 8);
        var head = _driveHead & 0x0F;
        if (head >= _heads || head >= _disk.Heads || _sectorNumber is 0 || _sectorNumber > _sectorsPerTrack || cylinder >= _disk.Cylinders) return false;
        lba = ((long)cylinder * _disk.Heads + head) * _disk.SectorsPerTrack + (_sectorNumber - 1);
        return true;
    }

    private bool IsValidAddress() => TryGetLba(out var lba) && _disk is not null && lba < _disk.TotalSectors;

    private void CompleteSector(bool write, bool timedReady = false)
    {
        if (write && timedDrives && !timedReady)
        {
            ScheduleTimedTransfer();
            return;
        }
        if (write)
        {
            if (!IsValidAddress() || _disk is not { IsWritable: true }) { Fail(0x10); return; }
            Span<byte> bytes = stackalloc byte[RawHardDiskImage.SectorSize];
            for (var i = 0; i < WordsPerSector; i++) { bytes[i * 2] = (byte)_buffer[i]; bytes[i * 2 + 1] = (byte)(_buffer[i] >> 8); }
            _disk.WriteSector(GetLba(), bytes);
        }
        Touch(write);
        AdvanceAddress();
        _sectorsRemaining--;
        if (_sectorsRemaining <= 0) { _phase = Phase.Idle; _status = Ready; RaiseIrq(); return; }
        if (write) { _wordIndex = 0; _status = Ready | Drq; RaiseIrq(); return; }
        if (timedDrives) { if (!IsValidAddress()) Fail(0x10); else ScheduleTimedTransfer(); return; }
        if (!LoadSector()) { Fail(0x10); return; }
        _status = Bsy | Dsc; _nextSectorReadyAt = long.MaxValue; _sectorDelayArmPending = true;
    }

    private void ScheduleTimedTransfer()
    {
        if (_disk is null || !TryGetLba(out var lba) || lba >= _disk.TotalSectors) { Fail(0x10); return; }
        // IBM 20 MB drive: 3573 rpm, 2/40/85 ms track/average/full-stroke access.
        // Interpolate seek time and assume equally spaced sectors on each track.
        var cylinder = (int)(lba / (_disk.Heads * _disk.SectorsPerTrack));
        var distance = Math.Abs(cylinder - _headCylinders[Selected]);
        var averageDistance = Math.Max(2, (_disk.Cylinders - 1) / 3);
        var seekMs = distance == 0 ? 0 : distance <= averageDistance
            ? 2 + 38L * (distance - 1) / (averageDistance - 1)
            : 40 + 45L * (distance - averageDistance) / Math.Max(1, _disk.Cylinders - 1 - averageDistance);
        var seek = (cpuClockHz * seekMs + 999) / 1000;
        var revolution = Math.Max(1, cpuClockHz * 60 / 3573);
        var target = revolution * (lba % _disk.SectorsPerTrack) / _disk.SectorsPerTrack;
        var rotation = (target - (_clock + seek) % revolution + revolution) % revolution;
        var transfer = (cpuClockHz * RawHardDiskImage.SectorSize * 8 + 4_999_999) / 5_000_000;
        _headCylinders[Selected] = cylinder;
        _pendingDelay = seek + rotation + transfer;
        _timedTransferPending = true; _status = Bsy | Dsc;
        _nextSectorReadyAt = long.MaxValue; _sectorDelayArmPending = true;
    }

    private long GetLba() { TryGetLba(out var lba); return lba; }

    private void AdvanceAddress()
    {
        if ((_driveHead & 0x40) != 0)
        {
            if (++_sectorNumber == 0) { if (++_cylinderLow == 0) { if (++_cylinderHigh == 0) _driveHead = (byte)((_driveHead & 0xF0) | ((_driveHead + 1) & 0x0F)); } }
        }
        else if (++_sectorNumber > _sectorsPerTrack)
        {
            _sectorNumber = 1;
            var head = (_driveHead & 0x0F) + 1;
            if (head >= _heads) { head = 0; var cylinder = (_cylinderLow | (_cylinderHigh << 8)) + 1; _cylinderLow = (byte)cylinder; _cylinderHigh = (byte)(cylinder >> 8); }
            _driveHead = (byte)((_driveHead & 0xF0) | head);
        }
        _sectorCount--;
    }

    private void Fail(byte error) { _phase = Phase.Idle; _error = error; _status = (byte)(Ready | Err); RaiseIrq(); }
    private void RaiseIrq() { if ((_control & 2) == 0) requestIrq14?.Invoke(); }
    private void Touch(bool write) { _lastWasWrite[Selected] = write; _lastActivityAt[Selected] = _clock; }

    private void WriteIdentifyString(int offset, string text)
    {
        for (var i = 0; i < text.Length / 2; i++) _buffer[offset + i] = (ushort)((text[i * 2] << 8) | text[(i * 2) + 1]);
    }
}

public readonly record struct Wd1003SectorAccess(byte DriveHead, byte CylinderHigh, byte CylinderLow, byte SectorNumber, long Lba);
