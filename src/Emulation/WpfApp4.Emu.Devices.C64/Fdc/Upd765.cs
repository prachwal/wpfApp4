using System.Collections.Concurrent;

namespace WpfApp4.Emu.Devices.Fdc;

/// <summary>
/// NEC µPD765A / Intel 8272 bez DMA i bez linii TC – tak, jak w Amstradzie CPC 6128 / DDI-1: procesor odpytuje MSR
/// i przenosi każdy bajt fazy wykonania przez rejestr danych. Napędy z obrazami <see cref="DskImage"/> (sektory po pełnym ID).
/// <para>Port z personal-004 <c>I8272Chip</c> (sprawdzony z AMSDOS i CP/M); poprawki: MSR w fazie wykonania odczytu = 0xF0
/// (RQM|DIO|EXM|CB), zapisu = 0xB0; koniec transferu bez TC (R = EOT) → ST0 0x40, ST1 0x80 (EN); bajt nieodebrany w ciągu
/// <see cref="CyclesPerByte"/> (32 µs przy 250 kbit/s MFM) → przepełnienie ST1 0x10; licznik startuje od pierwszego bajtu
/// (odstęp ID→dane nie jest modelowany); wyniki budowane zawsze w całości; Read ID podaje kolejne sektory ścieżki;
/// Recalibrate na nieistniejącym napędzie → ST0 0x70 (EC). Seek/Recalibrate natychmiastowe (bez czasu kroku).</para>
/// </summary>
public sealed class Upd765
{
    /// <summary>Bajt danych co 32 µs (250 kbit/s MFM) przy zegarze CPU 4 MHz.</summary>
    public const int CyclesPerByte = 128;

    private enum Phase { Idle, Command, Execution, Result }

    private sealed class Drive
    {
        public DskImage? Image;
        public int Cylinder;
        public int ReadIdIndex;
    }

    private readonly Drive[] _drives;
    private readonly ConcurrentQueue<(int Drive, DskImage? Image)> _pendingMedia = new();
    private readonly Queue<(byte St0, byte Pcn)> _interrupts = new();
    private readonly byte[] _command = new byte[9];
    private readonly byte[] _result = new byte[7];
    private readonly long[] _lastBusyClock;
    private readonly bool[] _lastBusyWrite;
    private readonly long _activityHoldCycles;
    private Phase _phase;
    private int _commandLength, _commandIndex, _resultCount, _resultIndex;
    private byte[] _buffer = [];
    private int _bufferIndex, _overrunCycles;
    private DskSector? _sector;
    private bool _motor;
    private long _clock;

    /// <param name="driveCount">Podłączone napędy (CPC: 1 albo 2). Linia US1 w CPC nie jest podłączona – jednostki 2/3 to 0/1.</param>
    public Upd765(int driveCount = 2, long cpuClockHz = 4_000_000)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(driveCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(driveCount, 2);
        _drives = Enumerable.Range(0, driveCount).Select(static _ => new Drive()).ToArray();
        _lastBusyClock = Enumerable.Repeat(long.MinValue / 2, driveCount).ToArray();
        _lastBusyWrite = new bool[driveCount];
        _activityHoldCycles = cpuClockHz / 8;
    }

    public int DriveCount => _drives.Length;
    public bool MotorOn => _motor;

    /// <summary>Zmiana nośnika z wątku UI; stosowana w najbliższym <see cref="Tick"/> (wątek emulacji).</summary>
    public void QueueDisk(int drive, DskImage? image)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _drives.Length);
        _pendingMedia.Enqueue((drive, image));
    }

    /// <summary>Natychmiastowe włożenie (wątek emulacji, testy, obraz z konfiguracji przed startem).</summary>
    public void InsertDisk(int drive, DskImage? image) => _drives[drive].Image = image;

    public DskImage? Disk(int drive) => _drives[drive].Image;
    public int Cylinder(int drive) => _drives[drive].Cylinder;

    /// <summary>Lampka: ostatni dostęp do sektorów napędu w ciągu ~1/8 s czasu CPU.</summary>
    public DriveActivity GetActivity(int drive)
    {
        if (Volatile.Read(ref _clock) - Volatile.Read(ref _lastBusyClock[drive]) >= _activityHoldCycles) return DriveActivity.Idle;
        return Volatile.Read(ref _lastBusyWrite[drive]) ? DriveActivity.Write : DriveActivity.Read;
    }

    /// <summary>Silnik wspólny dla wszystkich napędów (CPC: port FA7E bit 0). Napęd jest gotowy, gdy silnik pracuje i jest dyskietka.</summary>
    public void SetMotor(bool on) => _motor = on;

    public void Reset()
    {
        _phase = Phase.Idle;
        _commandIndex = _commandLength = _resultCount = _resultIndex = _bufferIndex = _overrunCycles = 0;
        _buffer = [];
        _sector = null;
        _interrupts.Clear();
        _motor = false;
    }

    /// <summary>Upływ czasu (T-stany CPU): nośniki z kolejki i przepełnienie, gdy procesor nie obsłużył bajtu na czas.</summary>
    public void Tick(int cpuCycles)
    {
        Volatile.Write(ref _clock, _clock + cpuCycles);
        while (_pendingMedia.TryDequeue(out var media))
        {
            _drives[media.Drive].Image = media.Image;
            _drives[media.Drive].ReadIdIndex = 0;
        }
        if (_phase != Phase.Execution || _overrunCycles <= 0) return;
        _overrunCycles -= cpuCycles;
        if (_overrunCycles <= 0) Finish(0x40, 0x10, 0);
    }

    /// <summary>Main Status Register: bit 7 RQM, 6 DIO (1 = FDC → CPU), 5 EXM (wykonanie bez DMA), 4 CB (zajęty).</summary>
    public byte ReadStatus() => _phase switch
    {
        Phase.Idle => 0x80,
        Phase.Command => 0x90,
        Phase.Execution => IsReadCommand ? (byte)0xF0 : (byte)0xB0,
        _ => 0xD0,
    };

    public byte ReadData()
    {
        if (_phase == Phase.Execution && IsReadCommand)
        {
            var value = _buffer[_bufferIndex++];
            _overrunCycles = CyclesPerByte;
            if (_bufferIndex == _buffer.Length) SectorDone();
            return value;
        }
        if (_phase != Phase.Result) return 0xFF;
        var result = _result[_resultIndex++];
        if (_resultIndex >= _resultCount) _phase = Phase.Idle;
        return result;
    }

    public void WriteData(byte value)
    {
        switch (_phase)
        {
            case Phase.Idle:
                _command[0] = value;
                _commandIndex = 1;
                _commandLength = CommandLength(value);
                if (_commandLength == 0) { Invalid(); return; }
                _phase = Phase.Command;
                if (_commandIndex == _commandLength) Execute();
                break;
            case Phase.Command:
                _command[_commandIndex++] = value;
                if (_commandIndex == _commandLength) Execute();
                break;
            case Phase.Execution when !IsReadCommand:
                _buffer[_bufferIndex++] = value;
                _overrunCycles = CyclesPerByte;
                if (_bufferIndex == _buffer.Length)
                {
                    if (Opcode == 0x0D) FormatDone();
                    else SectorDone();
                }
                break;
        }
    }

    private int Opcode => _command[0] & 0x1F;
    private bool IsReadCommand => Opcode is 0x06 or 0x0C;
    private int Unit => _command[1] & 3;
    private int HeadSelect => (_command[1] >> 2) & 1;
    private byte UnitHead => (byte)(_command[1] & 7);

    private static int CommandLength(byte command) => (command & 0x1F) switch
    {
        0x03 => 3,
        0x04 or 0x07 or 0x0A => 2,
        0x05 or 0x06 or 0x09 or 0x0C => 9,
        0x08 => 1,
        0x0D => 6,
        0x0F => 3,
        _ => 0, // Read Track, Scan, Version itd. – polecenie nieprawidłowe
    };

    /// <summary>Napęd wybrany poleceniem; null, gdy nie jest podłączony.</summary>
    private Drive? SelectedDrive => (Unit & 1) < _drives.Length ? _drives[Unit & 1] : null;

    private bool Ready(Drive? drive) => drive is { Image: not null } && _motor && HeadSelect < drive.Image.HeadCount;

    private void Execute()
    {
        var drive = SelectedDrive;
        switch (Opcode)
        {
            case 0x03: // Specify
                _phase = Phase.Idle;
                break;
            case 0x04: // Sense Drive Status → ST3
                byte st3 = UnitHead;
                if (drive is not null)
                {
                    if (drive.Cylinder == 0) st3 |= 0x10;
                    if (Ready(drive)) st3 |= 0x20;
                    if (drive.Image is { } image)
                    {
                        if (image.HeadCount > 1) st3 |= 0x08;
                        if (!image.IsWritable) st3 |= 0x40;
                    }
                }
                Result(st3);
                break;
            case 0x07: // Recalibrate
                if (drive is null) _interrupts.Enqueue(((byte)(0x70 | Unit), 0));
                else
                {
                    drive.Cylinder = 0;
                    _interrupts.Enqueue(((byte)(0x20 | Unit), 0));
                }
                _phase = Phase.Idle;
                break;
            case 0x0F: // Seek
                if (drive is not null) drive.Cylinder = _command[2];
                _interrupts.Enqueue(((byte)(0x20 | UnitHead), _command[2]));
                _phase = Phase.Idle;
                break;
            case 0x08: // Sense Interrupt Status
                if (_interrupts.TryDequeue(out var interrupt)) Result(interrupt.St0, interrupt.Pcn);
                else Invalid();
                break;
            case 0x0A: // Read ID
                ReadId(drive);
                break;
            case 0x05 or 0x06 or 0x09 or 0x0C: // Write / Read (Deleted) Data
                if (!Ready(drive)) { Finish(0x48, 0, 0); return; }
                if (Opcode is 0x05 or 0x09 && !drive!.Image!.IsWritable) { Finish(0x40, 0x02, 0); return; }
                StartSector(drive!);
                break;
            case 0x0D: // Format Track: CPU podaje SC × (C, H, R, N)
                if (!Ready(drive)) { Finish(0x48, 0, 0); return; }
                if (!drive!.Image!.IsWritable) { Finish(0x40, 0x02, 0); return; }
                MarkBusy(write: true);
                _buffer = new byte[_command[3] * 4];
                _bufferIndex = 0;
                _overrunCycles = 0;
                _phase = _buffer.Length == 0 ? Phase.Idle : Phase.Execution;
                if (_buffer.Length == 0) FormatDone();
                break;
            default:
                Invalid();
                break;
        }
    }

    private void ReadId(Drive? drive)
    {
        if (!Ready(drive)) { Result((byte)(0x48 | UnitHead), 0, 0, 0, 0, 0, 0); return; }
        MarkBusy(write: false);
        var sectors = drive!.Image!.Track(drive.Cylinder, HeadSelect)?.Sectors;
        if (sectors is not { Count: > 0 }) { Result((byte)(0x40 | UnitHead), 0x01, 0, 0, 0, 0, 0); return; }
        var sector = sectors[drive.ReadIdIndex++ % sectors.Count];
        Result(UnitHead, 0, 0, sector.C, sector.H, sector.R, sector.N);
    }

    /// <summary>Szuka sektora o ID (C, H, R, N) z polecenia na ścieżce pod głowicą i otwiera fazę wykonania.</summary>
    private void StartSector(Drive drive)
    {
        var write = !IsReadCommand;
        MarkBusy(write);
        var sectors = drive.Image!.Track(drive.Cylinder, HeadSelect)?.Sectors;
        if (sectors is not { Count: > 0 }) { Finish(0x40, 0x01, 0); return; } // MA: ścieżka bez znaczników adresu
        var sector = sectors.FirstOrDefault(s => s.C == _command[2] && s.H == _command[3] && s.R == _command[4] && s.N == _command[5]);
        if (sector is null)
        {
            byte st2 = sectors.Any(s => s.R == _command[4] && s.C != _command[2]) ? (byte)(_command[2] == 0xFF ? 0x12 : 0x10) : (byte)0;
            Finish(0x40, 0x04, st2); // ND (+ WC/BC: inny cylinder w ID)
            return;
        }
        _sector = sector;
        var length = _command[5] == 0 ? _command[8] : 128 << Math.Min((int)_command[5], 6);
        _buffer = new byte[length];
        if (!write) sector.Data.AsSpan(0, Math.Min(length, sector.Data.Length)).CopyTo(_buffer);
        _bufferIndex = 0;
        _overrunCycles = 0; // licznik od pierwszego bajtu: odstęp ID→dane nie jest modelowany
        _phase = Phase.Execution;
    }

    private void SectorDone()
    {
        var sector = _sector!;
        var drive = SelectedDrive!;
        if (!IsReadCommand)
        {
            _buffer.AsSpan(0, Math.Min(_buffer.Length, sector.Data.Length)).CopyTo(sector.Data);
            drive.Image!.MarkChanged();
        }
        // Błędy CRC zapisane w obrazie (ST1 DE / ST2 DD) i znacznik usuniętych danych niezgodny z poleceniem kończą transfer.
        var deleted = (sector.Status2 & 0x40) != 0;
        byte st1 = (byte)(sector.Status1 & 0x20), st2 = (byte)(sector.Status2 & 0x20);
        if (IsReadCommand && deleted != (Opcode == 0x0C)) st2 |= 0x40;
        if (IsReadCommand && (st1 | st2) != 0) { Finish((byte)((st1 & 0x20) != 0 || (st2 & 0x20) != 0 ? 0x40 : 0x00), st1, st2); return; }
        if (_command[4] == _command[6])
        {
            // CPC nie podaje TC: kontroler próbuje sektora EOT+1 i kończy błędem „end of cylinder”; C+1, R=1 wg tabeli µPD765.
            _command[2]++;
            _command[4] = 1;
            Finish(0x40, 0x80, 0);
            return;
        }
        _command[4]++;
        StartSector(drive);
    }

    private void FormatDone()
    {
        var drive = SelectedDrive!;
        var ids = new List<(byte, byte, byte, byte)>();
        for (var i = 0; i + 3 < _buffer.Length; i += 4) ids.Add((_buffer[i], _buffer[i + 1], _buffer[i + 2], _buffer[i + 3]));
        drive.Image!.FormatTrack(drive.Cylinder, HeadSelect, ids, _command[5]);
        drive.ReadIdIndex = 0;
        Finish(0, 0, 0);
    }

    private void Finish(byte st0, byte st1, byte st2) =>
        Result((byte)(st0 | UnitHead), st1, st2, _command[2], _command[3], _command[4], _command[5]);

    private void Invalid() => Result(0x80);

    private void Result(params byte[] bytes)
    {
        Array.Clear(_result);
        bytes.CopyTo(_result, 0);
        _resultCount = bytes.Length;
        _resultIndex = 0;
        _overrunCycles = 0;
        _phase = Phase.Result;
    }

    private void MarkBusy(bool write)
    {
        var index = Unit & 1;
        if (index >= _drives.Length) return;
        Volatile.Write(ref _lastBusyWrite[index], write);
        Volatile.Write(ref _lastBusyClock[index], _clock);
    }
}
