using System.Collections.Concurrent;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Fdc;

/// <summary>Kanał DMA, przez który kontroler przesyła dane do/z pamięci (w PC: 8237 kanał 2).</summary>
public interface IFdcDma
{
    /// <summary>Zapis bajtu do pamięci; false = kanał nieaktywny/zamaskowany.</summary>
    bool Write(byte value, out bool terminalCount);
    /// <summary>Odczyt bajtu z pamięci; false = kanał nieaktywny/zamaskowany.</summary>
    bool Read(out byte value, out bool terminalCount);
}

/// <summary>
/// Kontroler dyskietek NEC µPD765 jak w IBM PC (porty 3F2/3F4/3F5). Polecenia wykonują się atomowo po krótkim opóźnieniu;
/// dane idą przez DMA w całości, a na końcu zgłaszane jest IRQ6. Zakres: Read/Write Data, Read ID, Format Track, Recalibrate, Seek, Sense*, Specify.
/// </summary>
public sealed class Fdc765 : IPortMapped, IFloppyController
{
    private const int Drives = 4, CommandDelayCycles = 20_000, TrackStepCycles = 5_000;
    private readonly IFdcDma _dma;
    private readonly Action _raiseIrq;
    private readonly long _cpuClockHz;
    private readonly long _activityHoldCycles;
    private readonly bool _hasDataRateRegister;
    private readonly IDiskImage?[] _images = new IDiskImage?[Drives];
    private readonly byte[] _cylinder = new byte[Drives];
    private readonly bool[] _diskChanged = new bool[Drives];
    private readonly ConcurrentQueue<(int Drive, IDiskImage? Image)> _pendingMedia = new();
    private readonly long[] _lastBusyClock = Enumerable.Repeat(long.MinValue / 2, Drives).ToArray();
    private readonly bool[] _lastBusyWrite = new bool[Drives];
    private readonly Queue<byte[]> _pendingInterrupts = new();
    private readonly List<byte> _parameters = [];
    private readonly Queue<byte> _result = new();
    private byte _dor = 0x0C, _command;
    private int _expectedParameters;
    private long _delayRemaining, _clock;
    private int _dataRateKbps;
    private bool _executing;
    private Action? _complete;
    private volatile byte _motors;

    private readonly bool[] _eightyTrack = new bool[Drives];

    /// <summary>Napęd 80-ścieżkowy (1,2 MB i większe): dla nośnika 40-ścieżkowego BIOS wysyła pozycję 2×cylinder (double-step).</summary>
    public void SetEightyTrackDrive(int drive, bool eightyTrack) => _eightyTrack[drive] = eightyTrack;

    private bool DoubleStep(int drive, IDiskImage? image) => _eightyTrack[drive] && image is { Tracks: <= 40 };

    /// <summary>Liczba pozycji głowicy, które napęd może osiągnąć.</summary>
    private int PhysicalPositions(int drive, IDiskImage? image) => image is null || DoubleStep(drive, image) ? 80 : image.Tracks;

    /// <summary>Ścieżka dysku pod głowicą: przy double-step pozycja 2n odpowiada ścieżce n.</summary>
    private int DiskTrack(int drive, IDiskImage image) => DoubleStep(drive, image) ? _cylinder[drive] >> 1 : _cylinder[drive];

    public Fdc765(IFdcDma dma, Action raiseIrq, long cpuClockHz, bool atCompatible = false)
    {
        _dma = dma; _raiseIrq = raiseIrq; _cpuClockHz = cpuClockHz; _activityHoldCycles = cpuClockHz / 8;
        _hasDataRateRegister = atCompatible;
        _dataRateKbps = atCompatible ? 500 : 250;
    }

    public string Name => "NEC 765";
    public int DataRateKbps => _dataRateKbps;

    /// <summary>Rejestry 3F2h–3F5h (oraz 3F7h rejestru prędkości na kontrolerze zgodnym z AT).</summary>
    public IReadOnlyList<PortRange> Ports => _hasDataRateRegister
        ? [new(0x3F2, 0x3F5), new(0x3F7, 0x3F7)]
        : [new(0x3F2, 0x3F5)];

    public void QueueMedia(int drive, IDiskImage? image)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, Drives);
        _pendingMedia.Enqueue((drive, image));
    }

    /// <summary>Lampka świeci przy włączonym silniku (jak w stacji IBM) i przy pracy; zapis ma osobny kolor.</summary>
    public DriveActivity GetActivity(int drive)
    {
        var recent = Volatile.Read(ref _clock) - Volatile.Read(ref _lastBusyClock[drive]) < _activityHoldCycles;
        if (recent && Volatile.Read(ref _lastBusyWrite[drive])) return DriveActivity.Write;
        return recent || (_motors & (1 << drive)) != 0 ? DriveActivity.Read : DriveActivity.Idle;
    }

    public byte In(ushort port) => (port & 7) switch
    {
        4 => MainStatus(),
        5 => ReadData(),
        7 when _hasDataRateRegister => _diskChanged[_dor & 3] ? (byte)0x80 : (byte)0,
        _ => 0xFF
    };

    public void Out(ushort port, byte value)
    {
        switch (port & 7)
        {
            case 2: WriteDor(value); break;
            case 5: WriteData(value); break;
            case 7 when _hasDataRateRegister: _dataRateKbps = (value & 3) switch { 0 => 500, 1 => 300, 2 => 250, _ => 1_000 }; break;
        }
    }

    public void Advance(long cycles)
    {
        while (_pendingMedia.TryDequeue(out var change)) { _images[change.Drive] = change.Image; _diskChanged[change.Drive] = true; }
        Volatile.Write(ref _clock, _clock + cycles);
        if (!_executing) return;
        _delayRemaining -= cycles;
        if (_delayRemaining > 0) return;
        _executing = false;
        var complete = _complete;
        _complete = null;
        complete?.Invoke();
    }

    /// <summary>True while a command runs (its completion is a closure, so it cannot be saved).</summary>
    public bool IsBusy => _executing;

    /// <summary>Migawka stanu bezczynnego kontrolera. Trwające polecenie nie ma migawki: najpierw trzeba poczekać, aż skończy.</summary>
    public Fdc765State CaptureState()
    {
        if (_executing) throw new InvalidOperationException("Kontroler dyskietek wykonuje polecenie; migawkę można zapisać po jego zakończeniu.");
        return new Fdc765State(_dor, _motors, _command, _expectedParameters, _parameters.ToArray(), _result.ToArray(),
            _pendingInterrupts.ToArray(), Volatile.Read(ref _clock), _dataRateKbps, (byte[])_cylinder.Clone(), (bool[])_diskChanged.Clone(),
            (bool[])_eightyTrack.Clone(), (long[])_lastBusyClock.Clone(), (bool[])_lastBusyWrite.Clone());
    }

    /// <summary>Przywraca stan z <see cref="CaptureState"/>. Obrazy dysków i kolejka zmian nośnika nie są częścią stanu.</summary>
    public void RestoreState(Fdc765State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Cylinders.Length != Drives || state.DiskChanged.Length != Drives || state.EightyTrack.Length != Drives
            || state.LastBusyClock.Length != Drives || state.LastBusyWrite.Length != Drives)
            throw new System.IO.InvalidDataException("Stan FDC: zła liczba napędów.");
        _dor = state.Dor;
        _motors = state.Motors;
        _command = state.Command;
        _expectedParameters = state.ExpectedParameters;
        _parameters.Clear();
        _parameters.AddRange(state.Parameters);
        _result.Clear();
        foreach (var value in state.Result) _result.Enqueue(value);
        _pendingInterrupts.Clear();
        foreach (var interrupt in state.PendingInterrupts) _pendingInterrupts.Enqueue(interrupt);
        Volatile.Write(ref _clock, state.Clock);
        _dataRateKbps = state.DataRateKbps;
        _executing = false;
        _delayRemaining = 0;
        _complete = null;
        state.Cylinders.CopyTo(_cylinder, 0);
        state.DiskChanged.CopyTo(_diskChanged, 0);
        state.EightyTrack.CopyTo(_eightyTrack, 0);
        state.LastBusyClock.CopyTo(_lastBusyClock, 0);
        state.LastBusyWrite.CopyTo(_lastBusyWrite, 0);
    }

    public void Reset()
    {
        // Jak Bochs: po resecie DOR = 0Ch (kontroler pracuje, DMA/IRQ włączone). Z DOR=0 pierwszy zapis BIOS-u zgłaszał przerwanie wyjścia z resetu,
        // którego nikt nie czekał - zostawało w 40:3E ustawione bit 7 i odczyt z dyskietki kończył się "int13_diskette: ctrl not ready".
        _dor = 0x0C; _motors = 0; _executing = false; _complete = null;
        _parameters.Clear(); _result.Clear(); _pendingInterrupts.Clear();
        Array.Clear(_cylinder);
    }

    private byte MainStatus()
    {
        byte status = 0;
        if (!_executing)
        {
            status |= 0x80; // RQM
            if (_result.Count > 0) status |= 0x40 | 0x10; // DIO = FDC→CPU, busy
            else if (_parameters.Count > 0) status |= 0x10;
        }
        else status |= 0x10;
        return status;
    }

    private void WriteDor(byte value)
    {
        var wasRunning = (_dor & 0x04) != 0;
        _dor = value;
        _motors = (byte)(value >> 4);
        if ((value & 0x04) == 0)
        {
            _executing = false; _complete = null; _parameters.Clear(); _result.Clear(); _pendingInterrupts.Clear();
        }
        else if (!wasRunning)
        {
            // Wyjście z resetu: każdy napęd zgłasza zmianę stanu gotowości (ST0 = C0 | napęd).
            for (var drive = 0; drive < Drives; drive++) _pendingInterrupts.Enqueue([(byte)(0xC0 | drive), 0]);
            RaiseIrq();
        }
    }

    private void RaiseIrq()
    {
        if ((_dor & 0x08) != 0) _raiseIrq();
    }

    private byte ReadData() => _result.Count > 0 ? _result.Dequeue() : (byte)0;

    private void WriteData(byte value)
    {
        if (_executing || _result.Count > 0) return;
        if (_parameters.Count == 0)
        {
            _command = value;
            _expectedParameters = (value & 0x1F) switch
            {
                0x03 => 2, 0x04 => 1, 0x05 or 0x06 => 8, 0x07 => 1, 0x08 => 0, 0x0A => 1, 0x0D => 5, 0x0F => 2,
                _ => -1
            };
            if (_expectedParameters < 0) { _result.Enqueue(0x80); return; }
        }
        _parameters.Add(value);
        if (_parameters.Count - 1 == _expectedParameters) Execute();
    }

    private void Execute()
    {
        var p = _parameters.ToArray();
        _parameters.Clear();
        switch (_command & 0x1F)
        {
            case 0x03: break; // Specify: opóźnienia nie są modelowane.
            case 0x04: SenseDriveStatus(p[1]); break;
            case 0x07: Recalibrate(p[1] & 3); break;
            case 0x08: SenseInterrupt(); break;
            case 0x0F: Seek(p[1] & 3, p[2]); break;
            case 0x05 or 0x06: ReadWrite(p, write: (_command & 0x1F) == 0x05); break;
            case 0x0A: ReadId(p[1]); break;
            case 0x0D: FormatTrack(p); break;
        }
    }

    private void Begin(int drive, long delay, bool write, Action complete)
    {
        _executing = true; _delayRemaining = delay; _complete = complete;
        Volatile.Write(ref _lastBusyWrite[drive], write);
        Volatile.Write(ref _lastBusyClock[drive], _clock);
    }

    private void SenseDriveStatus(byte hdUs)
    {
        var drive = hdUs & 3;
        var image = _images[drive];
        var st3 = (byte)(hdUs & 7);
        if (image is { Sides: 2 }) st3 |= 0x08;
        if (_cylinder[drive] == 0) st3 |= 0x10;
        if (image is not null) st3 |= 0x20;
        if (image is { IsWritable: false }) st3 |= 0x40;
        _result.Enqueue(st3);
    }

    private void SenseInterrupt()
    {
        if (_pendingInterrupts.Count == 0) { _result.Enqueue(0x80); return; }
        var interrupt = _pendingInterrupts.Dequeue();
        _result.Enqueue(interrupt[0]);
        _result.Enqueue(interrupt[1]);
    }

    private void Recalibrate(int drive) => Move(drive, 0);

    private void Seek(int drive, byte cylinder) => Move(drive, cylinder);

    private void Move(int drive, byte target)
    {
        var distance = Math.Abs(_cylinder[drive] - target);
        Begin(drive, CommandDelayCycles + TrackStepCycles * distance, write: false, () =>
        {
            var image = _images[drive];
            // W PC linia READY jest na stałe aktywna: ruch głowicy powiedzie się także bez dyskietki (jak 40/80 ścieżek w pustym napędzie).
            var ok = target < PhysicalPositions(drive, image);
            if (ok) { _cylinder[drive] = target; if (target == 0) _diskChanged[drive] = false; }
            var st0 = (byte)(0x20 | drive | (ok ? 0 : 0x40));            _pendingInterrupts.Clear(); // Nieodebrane przerwania po resecie przestają być aktualne.
            _pendingInterrupts.Enqueue([st0, _cylinder[drive]]);
            RaiseIrq();
        });
    }

    private void ReadWrite(byte[] p, bool write)
    {
        // p: [cmd, HD/US, C, H, R, N, EOT, GPL, DTL]
        var drive = p[1] & 3;
        var head = (p[1] >> 2) & 1;
        int cylinder = p[2], headId = p[3], sector = p[4], sizeCode = p[5], eot = p[6];
        var multiTrack = (_command & 0x80) != 0;
        var sectorCount = Math.Max(1, eot - sector + 1);
        var sectorSize = sizeCode is >= 0 and <= 3 ? 128 << sizeCode : 512;
        var transferCycles = ((long)sectorCount * sectorSize * 8 * _cpuClockHz + _dataRateKbps * 1_000 - 1) / (_dataRateKbps * 1_000);
        // Niejawny seek (EIS=1 w 82077, jak w Bochs): BIOS Bochs wysyła odczyt z numerem cylindra bez osobnego SEEK.
        var seekCycles = 0L;
        if (_images[drive] is { } mounted && cylinder < mounted.Tracks && cylinder != DiskTrack(drive, mounted))
        {
            var target = DoubleStep(drive, mounted) ? cylinder << 1 : cylinder;
            seekCycles = (long)TrackStepCycles * Math.Abs(_cylinder[drive] - target);
            _cylinder[drive] = (byte)target;
        }
        Begin(drive, CommandDelayCycles + seekCycles + transferCycles, write, () =>
        {
            byte st1 = 0, st2 = 0;
            var image = _images[drive];
            var commandHead = head;
            // Napęd not-ready (brak dyskietki): µPD765 zgłasza to w ST0 (NR = bit 3, IC = 01), ST1/ST2 zostają 0.
            if (image is null) { Finish(drive, commandHead, 0, 0, cylinder, headId, sector, sizeCode, notReady: true); return; }
            if (write && !image.IsWritable) st1 = 0x02;
            else if (sizeCode != SizeCode(image.SectorSize) || cylinder != DiskTrack(drive, image) || head >= image.Sides
                     || sector < image.FirstSector || sector >= image.FirstSector + image.SectorsPerTrack)
            {
                st1 = 0x04;
                if (cylinder != DiskTrack(drive, image)) st2 = 0x10;
            }
            if (st1 == 0)
            {
                while (true)
                {
                    var terminal = write ? WriteSector(image, cylinder, head, sector, out st1) : ReadSector(image, cylinder, head, sector, out st1);
                    if (st1 != 0 || terminal) break;
                    if (sector < eot) { sector++; continue; }
                    if (multiTrack && head == 0 && image.Sides > 1) { head = 1; headId = 1; sector = image.FirstSector; continue; }
                    // Koniec ścieżki: cylinder+1. Z MT H przechodzi 1→0; bez MT H zostaje takie jak w komendzie.
                    sector = image.FirstSector; cylinder++;
                    if (multiTrack) headId = head = 0;
                    break;
                }
            }
            // ST0 HD (bit 2) to głowica z bajtu komendy; po wrap na końcu ścieżki H w fazie wyniku może się zmienić, ST0 nie.
            Finish(drive, commandHead, st1, st2, cylinder, headId, sector, sizeCode);
        });
    }

    // Zwraca true, gdy DMA zakończył transfer (TC) — wtedy polecenie kończy się na tym sektorze.
    private bool ReadSector(IDiskImage image, int cylinder, int head, int sector, out byte st1)
    {
        st1 = 0;
        foreach (var value in image.ReadSector(cylinder, head, sector).Span)
        {
            if (!_dma.Write(value, out var terminal)) { st1 = 0x10; return true; }
            if (terminal) return true;
        }
        return false;
    }

    private bool WriteSector(IDiskImage image, int cylinder, int head, int sector, out byte st1)
    {
        st1 = 0;
        var buffer = new byte[image.SectorSize];
        var terminal = false;
        for (var index = 0; index < buffer.Length; index++)
        {
            if (!_dma.Read(out buffer[index], out terminal)) { st1 = 0x10; return true; }
            if (terminal && index != buffer.Length - 1) { Array.Clear(buffer, index + 1, buffer.Length - index - 1); break; }
        }
        image.WriteSector(cylinder, head, sector, buffer);
        return terminal;
    }

    private void ReadId(byte hdUs)
    {
        var drive = hdUs & 3;
        var head = (hdUs >> 2) & 1;
        Begin(drive, CommandDelayCycles, write: false, () =>
        {
            var image = _images[drive];
            if (image is null) Finish(drive, head, 0, 0, _cylinder[drive], head, 1, 2, notReady: true);
            else if (head >= image.Sides) Finish(drive, head, 0x01, 0, _cylinder[drive], head, 1, 2);
            else Finish(drive, head, 0, 0, _cylinder[drive], head, image.FirstSector, SizeCode(image.SectorSize));
        });
    }

    private void FormatTrack(byte[] p)
    {
        // p: [cmd, HD/US, N, SC, GPL, D] — dane (C,H,R,N na sektor) pochodzą z DMA; zawartość wypełniana bajtem D.
        var drive = p[1] & 3;
        var head = (p[1] >> 2) & 1;
        Begin(drive, CommandDelayCycles * 4, write: true, () =>
        {
            byte st1 = 0;
            var image = _images[drive];
            if (image is null) { Finish(drive, head, 0, 0, _cylinder[drive], head, p[3], p[2], notReady: true); return; }
            else if (!image.IsWritable) st1 = 0x02;
            else
            {
                var filler = new byte[image.SectorSize];
                Array.Fill(filler, p[5]);
                for (var index = 0; index < p[3]; index++)
                {
                    for (var field = 0; field < 4; field++) _dma.Read(out _, out _);
                    var sector = image.FirstSector + index;
                    if (sector < image.FirstSector + image.SectorsPerTrack && head < image.Sides)
                        image.WriteSector(_cylinder[drive], head, sector, filler);
                }
            }
            Finish(drive, head, st1, 0, _cylinder[drive], head, p[3], p[2]);
        });
    }

    private void Finish(int drive, int head, byte st1, byte st2, int c, int h, int r, int n, bool notReady = false)
    {
        var st0 = (byte)(drive | (head << 2) | (st1 != 0 || st2 != 0 || notReady ? 0x40 : 0) | (notReady ? 0x08 : 0));
        foreach (var value in new[] { st0, st1, st2, (byte)c, (byte)h, (byte)r, (byte)n }) _result.Enqueue(value);
        RaiseIrq();
    }

    private static int SizeCode(int sectorSize) => sectorSize switch { 128 => 0, 256 => 1, 512 => 2, 1024 => 3, _ => -1 };
}
