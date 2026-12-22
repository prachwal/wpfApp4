using System.Collections.Concurrent;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Fdc;

/// <summary>Tryb przesyłania danych kontrolera NEC µPD765: DMA (IBM PC) albo PIO bez DMA/TC (Amstrad CPC, ZX Spectrum +3).</summary>
public enum FdcTransferMode
{
    Dma,
    Pio,
}

/// <summary>Kanał DMA, przez który kontroler przesyła dane do/z pamięci (w PC: 8237 kanał 2).</summary>
public interface IFdcDma
{
    /// <summary>Zapis bajtu do pamięci; false = kanał nieaktywny/zamaskowany.</summary>
    bool Write(byte value, out bool terminalCount);
    /// <summary>Odczyt bajtu z pamięci; false = kanał nieaktywny/zamaskowany.</summary>
    bool Read(out byte value, out bool terminalCount);
}

/// <summary>
/// Kontroler dyskietek NEC µPD765 / Intel 8272 w trybie DMA (IBM PC, porty 3F2/3F4/3F5/3F7, obrazy <see cref="IDiskImage"/>)
/// albo bez DMA i linii TC (Amstrad CPC 6128 / DDI-1, ZX Spectrum +3, odpytywanie MSR i obrazy <see cref="DskImage"/>).
/// </summary>
public sealed class Fdc765 : IPortMapped, IFloppyController
{
    /// <summary>Bajt danych co 32 µs (250 kbit/s MFM) przy zegarze CPU 4 MHz w trybie PIO.</summary>
    public const int CyclesPerByte = 128;

    private const int Drives = 4, CommandDelayCycles = 20_000, TrackStepCycles = 5_000;

    private enum PioPhase { Idle, Command, Execution, Result }

    private readonly FdcTransferMode _transferMode;
    private readonly int _driveCount;
    private readonly IFdcDma? _dma;
    private readonly Action? _raiseIrq;
    private readonly long _cpuClockHz;
    private readonly bool _timedDrives;
    private readonly long _activityHoldCycles;
    private readonly bool _hasDataRateRegister;
    private readonly IDiskImage?[] _images = new IDiskImage?[Drives];
    private readonly DskImage?[] _dskImages = new DskImage?[Drives];
    private readonly byte[] _cylinder = new byte[Drives];
    private readonly bool[] _diskChanged = new bool[Drives];
    private readonly int[] _readIdIndex = new int[Drives];
    private readonly ConcurrentQueue<(int Drive, bool IsDsk, IDiskImage? Image, DskImage? Dsk)> _pendingMedia = new();
    private readonly long[] _lastBusyClock = Enumerable.Repeat(long.MinValue / 2, Drives).ToArray();
    private readonly bool[] _lastBusyWrite = new bool[Drives];
    private readonly Queue<byte[]> _pendingInterrupts = new();
    private readonly List<byte> _parameters = [];
    private readonly Queue<byte> _result = new();
    private readonly byte[] _pioCommand = new byte[9];
    private readonly byte[] _pioResult = new byte[7];
    private readonly bool[] _eightyTrack = new bool[Drives];

    private byte _dor = 0x0C, _command;
    private int _expectedParameters;
    private long _delayRemaining, _clock;
    private int _dataRateKbps;
    private bool _executing;
    private Action? _complete;
    private volatile byte _motors;

    private PioPhase _pioPhase;
    private int _pioCommandLength, _pioCommandIndex, _pioResultCount, _pioResultIndex;
    private byte[] _pioBuffer = [];
    private int _pioBufferLength, _pioBufferIndex;
    private long _overrunCycles;
    private long _pioByteDelay;
    private bool _pioByteReady;
    private DskSector? _pioSector;
    private bool _motor;
    private readonly long[] _pioSeekRemaining = new long[Drives];
    private readonly byte[] _pioSeekTarget = new byte[Drives], _pioSeekUnit = new byte[Drives];
    private int _pioSeekMask;

    /// <summary>Napęd 80-ścieżkowy (1,2 MB i większe): dla nośnika 40-ścieżkowego BIOS wysyła pozycję 2×cylinder (double-step).</summary>
    public void SetEightyTrackDrive(int drive, bool eightyTrack) => _eightyTrack[drive] = eightyTrack;

    private bool DoubleStep(int drive, IDiskImage? image) => _eightyTrack[drive] && image is { Tracks: <= 40 };

    /// <summary>Liczba pozycji głowicy, które napęd może osiągnąć.</summary>
    private int PhysicalPositions(int drive, IDiskImage? image) => image is null || DoubleStep(drive, image) ? 80 : image.Tracks;

    /// <summary>Ścieżka dysku pod głowicą: przy double-step pozycja 2n odpowiada ścieżce n.</summary>
    private int DiskTrack(int drive, IDiskImage image) => DoubleStep(drive, image) ? _cylinder[drive] >> 1 : _cylinder[drive];

    public Fdc765(IFdcDma dma, Action raiseIrq, long cpuClockHz, bool atCompatible = false, bool timedDrives = false)
        : this(Drives, cpuClockHz, FdcTransferMode.Dma, dma, raiseIrq, atCompatible, timedDrives)
    {
    }

    /// <param name="driveCount">Podłączone napędy (CPC/ZX +3: 1 albo 2, PC: 4).</param>
    public Fdc765(
        int driveCount = 2,
        long cpuClockHz = 4_000_000,
        FdcTransferMode transferMode = FdcTransferMode.Pio,
        IFdcDma? dma = null,
        Action? raiseIrq = null,
        bool atCompatible = false,
        bool timedDrives = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(driveCount, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(driveCount, Drives);
        if (transferMode == FdcTransferMode.Dma)
        {
            ArgumentNullException.ThrowIfNull(dma);
            ArgumentNullException.ThrowIfNull(raiseIrq);
        }

        _transferMode = transferMode;
        _driveCount = driveCount;
        _dma = dma;
        _raiseIrq = raiseIrq;
        _cpuClockHz = cpuClockHz;
        _timedDrives = timedDrives && atCompatible;
        _activityHoldCycles = cpuClockHz / 8;
        _hasDataRateRegister = atCompatible;
        _dataRateKbps = atCompatible ? 500 : 250;
    }

    public string Name => "NEC 765";
    public FdcTransferMode TransferMode => _transferMode;
    public int DriveCount => _driveCount;
    public int DataRateKbps => _dataRateKbps;
    public bool MotorOn => _transferMode == FdcTransferMode.Pio ? _motor : _motors != 0;

    // perf-reviewed 2026-12-21: Release, 5M idle Advance/IRQ pairs, best of seven, 53.30 -> 53.72 ms, 0 B.
    /// <summary>Interrupt output of the controller, cleared by reading the result or sensing a seek.</summary>
    public bool InterruptRequest => _pendingInterrupts.Count != 0
        || (_pioPhase >= PioPhase.Execution && ((_pioPhase == PioPhase.Execution && _pioByteReady)
            || (_pioPhase == PioPhase.Result && _pioResultCount == 7 && _pioResultIndex == 0)));

    /// <summary>Report an external READY transition to the controller's drive polling logic.</summary>
    public void SignalReadyChange(int drive, bool ready)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _driveCount);
        _pendingInterrupts.Enqueue([(byte)(0xc0 | drive | (ready ? 0 : 0x08)), _cylinder[drive]]);
    }

    /// <summary>Whether the PIO drive has media and its motor is running.</summary>
    public bool IsPioDriveReady(int drive) => drive >= 0 && drive < _driveCount && _motor
        && (_images[drive] is not null || _dskImages[drive] is not null);

    /// <summary>Assert the external terminal-count line on a PIO controller.</summary>
    public void TerminalCount()
    {
        // TC may arrive just after the final byte, before the CPU reads the
        // end-of-cylinder result. Treat that boundary as normal termination.
        if (_transferMode == FdcTransferMode.Pio && _pioPhase == PioPhase.Result
            && _pioResultCount == 7 && _pioResultIndex == 0
            && (_pioResult[0] & 0xC0) == 0x40 && _pioResult[1] == 0x80 && _pioResult[2] == 0)
        {
            _pioResult[0] &= 0x3F;
            _pioResult[1] = 0;
            return;
        }
        if (_transferMode == FdcTransferMode.Pio && _pioPhase == PioPhase.Execution)
        {
            if (PioOpcode is 0x05 or 0x09 && _pioBufferIndex > 0)
            {
                _pioBuffer.AsSpan(_pioBufferIndex, _pioBufferLength - _pioBufferIndex).Clear();
                WritePioSector();
            }
            PioFinish(0, 0, 0);
        }
    }

    /// <summary>Rejestry 3F2h–3F5h (oraz 3F7h rejestru prędkości na kontrolerze zgodnym z AT).</summary>
    public IReadOnlyList<PortRange> Ports => _hasDataRateRegister
        ? [new(0x3F2, 0x3F5), new(0x3F7, 0x3F7)]
        : [new(0x3F2, 0x3F5)];

    public void QueueMedia(int drive, IDiskImage? image)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _driveCount);
        _pendingMedia.Enqueue((drive, IsDsk: false, image, null));
    }

    /// <summary>Zmiana nośnika DSK z wątku UI; stosowana w najbliższym <see cref="Advance"/> (wątek emulacji).</summary>
    public void QueueDisk(int drive, DskImage? image)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _driveCount);
        _pendingMedia.Enqueue((drive, IsDsk: true, null, image));
    }

    /// <summary>Natychmiastowe włożenie obrazu DSK (wątek emulacji, testy, obraz z konfiguracji przed startem).</summary>
    public void InsertDisk(int drive, DskImage? image)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _driveCount);
        _dskImages[drive] = image;
        _images[drive] = null;
        _readIdIndex[drive] = 0;
    }

    /// <summary>Mount a sector image immediately, on the emulation thread or before restoring state.</summary>
    public void Insert(int drive, IDiskImage? image)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _driveCount);
        _images[drive] = image;
        _dskImages[drive] = null;
        _readIdIndex[drive] = 0;
        _diskChanged[drive] = true;
    }

    public DskImage? Disk(int drive)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _driveCount);
        return _dskImages[drive];
    }

    public int Cylinder(int drive)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drive);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drive, _driveCount);
        return _cylinder[drive];
    }

    /// <summary>Silnik wspólny dla wszystkich napędów w trybie PIO (CPC: port FA7E bit 0, ZX +3: port 1FFD bit 3).</summary>
    public void SetMotor(bool on) => _motor = on;

    /// <summary>Lampka świeci przy włączonym silniku (jak w stacji IBM) i przy pracy; zapis ma osobny kolor.</summary>
    public DriveActivity GetActivity(int drive)
    {
        var recent = Volatile.Read(ref _clock) - Volatile.Read(ref _lastBusyClock[drive]) < _activityHoldCycles;
        if (recent && Volatile.Read(ref _lastBusyWrite[drive])) return DriveActivity.Write;
        return recent || (_motors & (1 << drive)) != 0 ? DriveActivity.Read : DriveActivity.Idle;
    }

    public byte In(ushort port) => (port & 7) switch
    {
        4 => ReadStatus(),
        5 => ReadData(),
        7 when _hasDataRateRegister => _diskChanged[_dor & 3] ? (byte)0x80 : (byte)0,
        _ => 0xFF
    };

    public void Out(ushort port, byte value)
    {
        switch (port & 7)
        {
            case 2 when _transferMode == FdcTransferMode.Dma: WriteDor(value); break;
            case 5: WriteData(value); break;
            case 7 when _hasDataRateRegister: _dataRateKbps = (value & 3) switch { 0 => 500, 1 => 300, 2 => 250, _ => 1_000 }; break;
        }
    }

    public byte ReadStatus() => _transferMode == FdcTransferMode.Pio ? ReadPioStatus() : MainStatus();

    public byte ReadData() => _transferMode == FdcTransferMode.Pio
        ? ReadPioData()
        : (_result.Count > 0 ? _result.Dequeue() : (byte)0);

    public void WriteData(byte value)
    {
        if (_transferMode == FdcTransferMode.Pio)
        {
            WritePioData(value);
            return;
        }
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
        if (_parameters.Count - 1 == _expectedParameters) ExecuteDma();
    }

    public void Advance(long cycles)
    {
        while (_pendingMedia.TryDequeue(out var change))
        {
            if (change.IsDsk)
            {
                _dskImages[change.Drive] = change.Dsk;
                _images[change.Drive] = null;
                _readIdIndex[change.Drive] = 0;
            }
            else
            {
                _images[change.Drive] = change.Image;
                _dskImages[change.Drive] = null;
                _diskChanged[change.Drive] = true;
            }
        }
        Volatile.Write(ref _clock, _clock + cycles);
        if (_transferMode == FdcTransferMode.Pio)
        {
            AdvancePio(cycles);
            return;
        }
        if (!_executing) return;
        _delayRemaining -= cycles;
        if (_delayRemaining > 0) return;
        _executing = false;
        var complete = _complete;
        _complete = null;
        complete?.Invoke();
    }

    /// <summary>True while a command runs (its completion is a closure in DMA mode, so it cannot be saved).</summary>
    public bool IsBusy => _transferMode == FdcTransferMode.Pio ? _pioPhase != PioPhase.Idle : _executing;

    /// <summary>PIO transfers are saved with their byte position. DMA completion callbacks cannot be saved.</summary>
    public Fdc765State CaptureState()
    {
        if (_transferMode == FdcTransferMode.Dma && IsBusy)
            throw new InvalidOperationException("Cannot save an active DMA command.");
        Fdc765PioState? pio = _transferMode == FdcTransferMode.Pio
            ? new((int)_pioPhase, (byte[])_pioCommand.Clone(), (byte[])_pioResult.Clone(),
                _pioCommandLength, _pioCommandIndex, _pioResultCount, _pioResultIndex,
                (byte[])_pioBuffer.Clone(), _pioBufferLength, _pioBufferIndex, _overrunCycles, _motor, (int[])_readIdIndex.Clone(),
                (long[])_pioSeekRemaining.Clone(), (byte[])_pioSeekTarget.Clone(), (byte[])_pioSeekUnit.Clone(),
                _pioByteReady, _pioByteDelay)
            : null;
        return new Fdc765State(_dor, _motors, _command, _expectedParameters, _parameters.ToArray(), _result.ToArray(),
            _pendingInterrupts.ToArray(), Volatile.Read(ref _clock), _dataRateKbps, (byte[])_cylinder.Clone(), (bool[])_diskChanged.Clone(),
            (bool[])_eightyTrack.Clone(), (long[])_lastBusyClock.Clone(), (bool[])_lastBusyWrite.Clone(), pio);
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
        _pioPhase = PioPhase.Idle;
        _pioCommandIndex = _pioCommandLength = _pioResultCount = _pioResultIndex = _pioBufferIndex = _pioBufferLength = 0;
        _overrunCycles = _pioByteDelay = 0;
        _pioByteReady = false;
        _pioSector = null;
        _motor = false;
        _pioSeekMask = 0;
        Array.Clear(_pioSeekRemaining);
        state.Cylinders.CopyTo(_cylinder, 0);
        state.DiskChanged.CopyTo(_diskChanged, 0);
        state.EightyTrack.CopyTo(_eightyTrack, 0);
        state.LastBusyClock.CopyTo(_lastBusyClock, 0);
        state.LastBusyWrite.CopyTo(_lastBusyWrite, 0);
        if (state.Pio is { } pio && _transferMode == FdcTransferMode.Pio)
        {
            if (!Enum.IsDefined((PioPhase)pio.Phase) || pio.Command.Length != _pioCommand.Length
                || pio.Result.Length != _pioResult.Length || pio.ReadIdIndex.Length != Drives
                || pio.BufferLength < 0 || pio.BufferLength > pio.Buffer.Length
                || pio.BufferIndex < 0 || pio.BufferIndex > pio.BufferLength
                || pio.CommandIndex < 0 || pio.CommandIndex > _pioCommand.Length
                || pio.ResultIndex < 0 || pio.ResultIndex > pio.ResultCount || pio.ResultCount > _pioResult.Length
                || pio.ByteDelay < 0 || pio.OverrunCycles < 0)
                throw new InvalidDataException("Invalid PIO controller state.");
            _pioPhase = (PioPhase)pio.Phase;
            pio.Command.CopyTo(_pioCommand, 0);
            pio.Result.CopyTo(_pioResult, 0);
            _pioCommandLength = pio.CommandLength; _pioCommandIndex = pio.CommandIndex;
            _pioResultCount = pio.ResultCount; _pioResultIndex = pio.ResultIndex;
            _pioBuffer = (byte[])pio.Buffer.Clone(); _pioBufferLength = pio.BufferLength; _pioBufferIndex = pio.BufferIndex;
            _overrunCycles = pio.OverrunCycles; _motor = pio.Motor;
            _pioByteReady = _pioPhase == PioPhase.Execution && (pio.ByteReady ?? true);
            _pioByteDelay = pio.ByteDelay;
            if (_pioByteReady && _overrunCycles == 0) _overrunCycles = PioByteCycles;
            pio.ReadIdIndex.CopyTo(_readIdIndex, 0);
            if (pio.SeekRemaining is { } remaining && pio.SeekTarget is { } targets && pio.SeekUnit is { } units)
            {
                if (remaining.Length != Drives || targets.Length != Drives || units.Length != Drives)
                    throw new InvalidDataException("Invalid PIO seek state.");
                remaining.CopyTo(_pioSeekRemaining, 0); targets.CopyTo(_pioSeekTarget, 0); units.CopyTo(_pioSeekUnit, 0);
                for (int index = 0; index < Drives; index++)
                    if (remaining[index] > 0) _pioSeekMask |= 1 << index;
            }
            if (_pioPhase == PioPhase.Execution && PioOpcode != 0x0D && PioSelectedDriveIndex is var drive && drive >= 0)
                _pioSector = FindPioSector(drive);
            if (_pioPhase == PioPhase.Execution && PioOpcode != 0x0D && _pioSector is null)
                throw new InvalidDataException("The saved PIO sector is not mounted.");
        }
    }

    public void Reset()
    {
        if (_transferMode == FdcTransferMode.Pio)
        {
            _pioPhase = PioPhase.Idle;
            _pioCommandIndex = _pioCommandLength = _pioResultCount = _pioResultIndex = _pioBufferIndex = _pioBufferLength = 0;
            _overrunCycles = _pioByteDelay = 0;
            _pioByteReady = false;
            _pioSector = null;
            _pendingInterrupts.Clear();
            _motor = false;
            _pioSeekMask = 0;
            Array.Clear(_pioSeekRemaining);
            return;
        }

        // Jak Bochs: po resecie DOR = 0Ch (kontroler pracuje, DMA/IRQ włączone). Z DOR=0 pierwszy zapis BIOS-u zgłaszał przerwanie wyjścia z resetu,
        // którego nikt nie czekał - zostawało w 40:3E ustawione bit 7 i odczyt z dyskietki kończył się "int13_diskette: ctrl not ready".
        _dor = 0x0C; _motors = 0; _executing = false; _complete = null;
        _parameters.Clear(); _result.Clear(); _pendingInterrupts.Clear();
        Array.Clear(_cylinder);
    }

    // --- Tryb DMA (IBM PC) ---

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
        if ((_dor & 0x08) != 0) _raiseIrq?.Invoke();
    }

    private void ExecuteDma()
    {
        var p = _parameters.ToArray();
        _parameters.Clear();
        switch (_command & 0x1F)
        {
            case 0x03: break; // Specify: opóźnienia nie są modelowane.
            case 0x04: SenseDriveStatusDma(p[1]); break;
            case 0x07: RecalibrateDma(p[1] & 3); break;
            case 0x08: SenseInterruptDma(); break;
            case 0x0F: SeekDma(p[1] & 3, p[2]); break;
            case 0x05 or 0x06: ReadWriteDma(p, write: (_command & 0x1F) == 0x05); break;
            case 0x0A: ReadIdDma(p[1]); break;
            case 0x0D: FormatTrackDma(p); break;
        }
    }

    private void BeginDma(int drive, long delay, bool write, Action complete)
    {
        _executing = true; _delayRemaining = delay; _complete = complete;
        MarkBusy(drive, write);
    }

    private void SenseDriveStatusDma(byte hdUs)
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

    private void SenseInterruptDma()
    {
        if (_pendingInterrupts.Count == 0) { _result.Enqueue(0x80); return; }
        var interrupt = _pendingInterrupts.Dequeue();
        _result.Enqueue(interrupt[0]);
        _result.Enqueue(interrupt[1]);
    }

    private void RecalibrateDma(int drive) => MoveDma(drive, 0);

    private void SeekDma(int drive, byte cylinder) => MoveDma(drive, cylinder);

    private void MoveDma(int drive, byte target)
    {
        var distance = Math.Abs(_cylinder[drive] - target);
        var delay = _timedDrives && _images[drive] is { Tracks: 80, SectorsPerTrack: 15, SectorSize: 512 }
            ? FloppySeekCycles(distance) : CommandDelayCycles + TrackStepCycles * distance;
        BeginDma(drive, delay, write: false, () =>
        {
            var image = _images[drive];
            // W PC linia READY jest na stałe aktywna: ruch głowicy powiedzie się także bez dyskietki (jak 40/80 ścieżek w pustym napędzie).
            var ok = target < PhysicalPositions(drive, image);
            if (ok) { _cylinder[drive] = target; if (target == 0) _diskChanged[drive] = false; }
            var st0 = (byte)(0x20 | drive | (ok ? 0 : 0x40));
            _pendingInterrupts.Clear(); // Nieodebrane przerwania po resecie przestają być aktualne.
            _pendingInterrupts.Enqueue([st0, _cylinder[drive]]);
            RaiseIrq();
        });
    }

    private void ReadWriteDma(byte[] p, bool write)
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
            var distance = Math.Abs(_cylinder[drive] - target);
            seekCycles = _timedDrives && mounted is { Tracks: 80, SectorsPerTrack: 15, SectorSize: 512 }
                ? FloppySeekCycles(distance) : (long)TrackStepCycles * distance;
            _cylinder[drive] = (byte)target;
        }
        // IBM 1.2 MB drive: 360 rpm, 3 ms track-to-track, 18 ms settling.
        // Sector positions are evenly spaced; index phase is based on the controller clock.
        var timedDisk = _timedDrives && _images[drive] is { Tracks: 80, SectorsPerTrack: 15, SectorSize: 512 };
        var rotation = timedDisk && _images[drive] is { } disk
            ? FloppyRotationWait(sector - disk.FirstSector, disk.SectorsPerTrack, seekCycles) : 0;
        BeginDma(drive, (timedDisk ? rotation : CommandDelayCycles) + seekCycles + transferCycles, write, () =>
        {
            byte st1 = 0, st2 = 0;
            var image = _images[drive];
            var commandHead = head;
            // Napęd not-ready (brak dyskietki): µPD765 zgłasza to w ST0 (NR = bit 3, IC = 01), ST1/ST2 zostają 0.
            if (image is null) { FinishDma(drive, commandHead, 0, 0, cylinder, headId, sector, sizeCode, notReady: true); return; }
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
                    var terminal = write ? WriteSectorDma(image, cylinder, head, sector, out st1) : ReadSectorDma(image, cylinder, head, sector, out st1);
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
            FinishDma(drive, commandHead, st1, st2, cylinder, headId, sector, sizeCode);
        });
    }

    private long FloppySeekCycles(int distance) => distance == 0 ? 1 :
        (_cpuClockHz * (3L * distance + 18) + 999) / 1000;

    private long FloppyRotationWait(int sectorIndex, int sectorsPerTrack, long seekCycles)
    {
        if (sectorIndex < 0 || sectorIndex >= sectorsPerTrack) return 0;
        var revolution = Math.Max(1, _cpuClockHz / 6);
        var target = revolution * sectorIndex / sectorsPerTrack;
        var phase = (_clock + seekCycles) % revolution;
        return (target - phase + revolution) % revolution;
    }

    // Zwraca true, gdy DMA zakończył transfer (TC) — wtedy polecenie kończy się na tym sektorze.
    private bool ReadSectorDma(IDiskImage image, int cylinder, int head, int sector, out byte st1)
    {
        st1 = 0;
        var dma = _dma!;
        foreach (var value in image.ReadSector(cylinder, head, sector).Span)
        {
            if (!dma.Write(value, out var terminal)) { st1 = 0x10; return true; }
            if (terminal) return true;
        }
        return false;
    }

    private bool WriteSectorDma(IDiskImage image, int cylinder, int head, int sector, out byte st1)
    {
        st1 = 0;
        var dma = _dma!;
        var buffer = new byte[image.SectorSize];
        var terminal = false;
        for (var index = 0; index < buffer.Length; index++)
        {
            if (!dma.Read(out buffer[index], out terminal)) { st1 = 0x10; return true; }
            if (terminal && index != buffer.Length - 1) { Array.Clear(buffer, index + 1, buffer.Length - index - 1); break; }
        }
        image.WriteSector(cylinder, head, sector, buffer);
        return terminal;
    }

    private void ReadIdDma(byte hdUs)
    {
        var drive = hdUs & 3;
        var head = (hdUs >> 2) & 1;
        BeginDma(drive, CommandDelayCycles, write: false, () =>
        {
            var image = _images[drive];
            if (image is null) FinishDma(drive, head, 0, 0, _cylinder[drive], head, 1, 2, notReady: true);
            else if (head >= image.Sides) FinishDma(drive, head, 0x01, 0, _cylinder[drive], head, 1, 2);
            else FinishDma(drive, head, 0, 0, _cylinder[drive], head, image.FirstSector, SizeCode(image.SectorSize));
        });
    }

    private void FormatTrackDma(byte[] p)
    {
        // p: [cmd, HD/US, N, SC, GPL, D] — dane (C,H,R,N na sektor) pochodzą z DMA; zawartość wypełniana bajtem D.
        var drive = p[1] & 3;
        var head = (p[1] >> 2) & 1;
        BeginDma(drive, CommandDelayCycles * 4, write: true, () =>
        {
            byte st1 = 0;
            var image = _images[drive];
            if (image is null) { FinishDma(drive, head, 0, 0, _cylinder[drive], head, p[3], p[2], notReady: true); return; }
            else if (!image.IsWritable) st1 = 0x02;
            else
            {
                var dma = _dma!;
                var filler = new byte[image.SectorSize];
                Array.Fill(filler, p[5]);
                for (var index = 0; index < p[3]; index++)
                {
                    for (var field = 0; field < 4; field++) dma.Read(out _, out _);
                    var sector = image.FirstSector + index;
                    if (sector < image.FirstSector + image.SectorsPerTrack && head < image.Sides)
                        image.WriteSector(_cylinder[drive], head, sector, filler);
                }
            }
            FinishDma(drive, head, st1, 0, _cylinder[drive], head, p[3], p[2]);
        });
    }

    private void FinishDma(int drive, int head, byte st1, byte st2, int c, int h, int r, int n, bool notReady = false)
    {
        var st0 = (byte)(drive | (head << 2) | (st1 != 0 || st2 != 0 || notReady ? 0x40 : 0) | (notReady ? 0x08 : 0));
        _result.Enqueue(st0);
        _result.Enqueue(st1);
        _result.Enqueue(st2);
        _result.Enqueue((byte)c);
        _result.Enqueue((byte)h);
        _result.Enqueue((byte)r);
        _result.Enqueue((byte)n);
        RaiseIrq();
    }

    private static int SizeCode(int sectorSize) => sectorSize switch { 128 => 0, 256 => 1, 512 => 2, 1024 => 3, _ => -1 };

    // --- Tryb PIO bez DMA i bez linii TC (Amstrad CPC, ZX Spectrum +3) ---

    private int PioOpcode => _pioCommand[0] & 0x1F;
    private bool IsPioReadCommand => PioOpcode is 0x06 or 0x0C;
    private int PioUnit => _pioCommand[1] & 3;
    private int PioHeadSelect => (_pioCommand[1] >> 2) & 1;
    private byte PioUnitHead => (byte)(_pioCommand[1] & 7);
    /// <summary>Linia US1 w CPC/ZX+3 nie jest podłączona – jednostki 2/3 mapują na 0/1; -1 gdy napęd niepodłączony.</summary>
    private int PioSelectedDriveIndex => (PioUnit & 1) < _driveCount ? (PioUnit & 1) : -1;

    private bool PioReady(int driveIndex) => driveIndex >= 0 && _motor
        && ((_dskImages[driveIndex] is { } dsk && PioHeadSelect < dsk.HeadCount)
            || (_images[driveIndex] is { } image && PioHeadSelect < image.Sides));

    private bool PioWritable(int drive) => _dskImages[drive]?.IsWritable ?? _images[drive]?.IsWritable ?? false;

    private DskSector? FindPioSector(int drive)
    {
        int track = _cylinder[drive], side = PioHeadSelect;
        byte c = _pioCommand[2], h = _pioCommand[3], r = _pioCommand[4], n = _pioCommand[5];
        if (_dskImages[drive]?.Track(track, side)?.Sectors is { } sectors)
            return sectors.FirstOrDefault(s => s.C == c && s.H == h && s.R == r && s.N == n);
        if (_images[drive] is not { } image || track >= image.Tracks || c != track || h != side
            || r < image.FirstSector || r >= image.FirstSector + image.GetSectorCount(track, side)
            || SizeCode(image.GetSectorSize(track, side, r)) != n) return null;
        return new DskSector(c, h, r, n, 0, 0, image.ReadSector(track, side, r).ToArray());
    }

    private void AdvancePio(long cycles)
    {
        if (_pioSeekMask != 0)
        {
            for (int drive = 0; drive < _driveCount; drive++)
            {
                if ((_pioSeekMask & (1 << drive)) == 0) continue;
                _pioSeekRemaining[drive] -= cycles;
                if (_pioSeekRemaining[drive] > 0) continue;
                _pioSeekRemaining[drive] = 0;
                _pioSeekMask &= ~(1 << drive);
                _cylinder[drive] = _pioSeekTarget[drive];
                _pendingInterrupts.Enqueue([(byte)(0x20 | _pioSeekUnit[drive]), _cylinder[drive]]);
            }
        }
        if (_pioPhase != PioPhase.Execution || cycles <= 0) return;
        if (!_pioByteReady)
        {
            if (cycles < _pioByteDelay) { _pioByteDelay -= cycles; return; }
            cycles -= _pioByteDelay;
            _pioByteDelay = 0;
            _pioByteReady = true;
            _overrunCycles = PioByteCycles;
        }
        _overrunCycles -= cycles;
        if (_overrunCycles <= 0) PioFinish(0x40, 0x10, 0);
    }

    private long PioByteCycles => Math.Max(1, (_cpuClockHz * 8 + _dataRateKbps * 1000 - 1) / (_dataRateKbps * 1000));

    private void StartPioByte(long delay)
    {
        _pioByteDelay = delay;
        _pioByteReady = delay == 0;
        _overrunCycles = _pioByteReady ? PioByteCycles : 0;
    }

    private void ConsumePioByte()
    {
        _pioByteDelay = _overrunCycles;
        _pioByteReady = false;
        _overrunCycles = 0;
    }

    /// <summary>Main Status Register w trybie PIO: bit 7 RQM, 6 DIO (1 = FDC → CPU), 5 EXM (wykonanie bez DMA), 4 CB (zajęty).</summary>
    private byte ReadPioStatus() => (byte)(_pioSeekMask | (_pioPhase switch
    {
        PioPhase.Idle => 0x80,
        PioPhase.Command => 0x90,
        PioPhase.Execution => IsPioReadCommand ? (_pioByteReady ? (byte)0xF0 : (byte)0x70)
            : (_pioByteReady ? (byte)0xB0 : (byte)0x30),
        _ => 0xD0,
    }));

    private byte ReadPioData()
    {
        if (_pioPhase == PioPhase.Execution && IsPioReadCommand && _pioByteReady)
        {
            var value = _pioBuffer[_pioBufferIndex++];
            ConsumePioByte();
            if (_pioBufferIndex == _pioBufferLength) PioSectorDone();
            return value;
        }
        if (_pioPhase != PioPhase.Result) return 0xFF;
        var result = _pioResult[_pioResultIndex++];
        if (_pioResultIndex >= _pioResultCount) _pioPhase = PioPhase.Idle;
        return result;
    }

    private void WritePioData(byte value)
    {
        switch (_pioPhase)
        {
            case PioPhase.Idle:
                _pioCommand[0] = value;
                _pioCommandIndex = 1;
                _pioCommandLength = PioCommandLength(value);
                if (_pioCommandLength == 0) { PioInvalid(); return; }
                _pioPhase = PioPhase.Command;
                if (_pioCommandIndex == _pioCommandLength) ExecutePio();
                break;
            case PioPhase.Command:
                _pioCommand[_pioCommandIndex++] = value;
                if (_pioCommandIndex == _pioCommandLength) ExecutePio();
                break;
            case PioPhase.Execution when !IsPioReadCommand && _pioByteReady:
                _pioBuffer[_pioBufferIndex++] = value;
                ConsumePioByte();
                if (_pioBufferIndex == _pioBufferLength)
                {
                    if (PioOpcode == 0x0D) PioFormatDone();
                    else PioSectorDone();
                }
                break;
        }
    }

    private static int PioCommandLength(byte command) => (command & 0x1F) switch
    {
        0x03 => 3,
        0x04 or 0x07 or 0x0A => 2,
        0x05 or 0x06 or 0x09 or 0x0C => 9,
        0x08 => 1,
        0x0D => 6,
        0x0F => 3,
        _ => 0,
    };

    private void ExecutePio()
    {
        var driveIndex = PioSelectedDriveIndex;
        switch (PioOpcode)
        {
            case 0x03: // Specify
                _pioPhase = PioPhase.Idle;
                break;
            case 0x04: // Sense Drive Status → ST3
                SenseDriveStatusPio(driveIndex);
                break;
            case 0x07: // Recalibrate
                if (driveIndex < 0) _pendingInterrupts.Enqueue([(byte)(0x70 | PioUnit), 0]);
                else BeginPioSeek(driveIndex, 0, (byte)PioUnit);
                _pioPhase = PioPhase.Idle;
                break;
            case 0x0F: // Seek
                if (driveIndex >= 0) BeginPioSeek(driveIndex, _pioCommand[2], (byte)PioUnitHead);
                else _pendingInterrupts.Enqueue([(byte)(0x70 | PioUnitHead), 0]);
                _pioPhase = PioPhase.Idle;
                break;
            case 0x08: // Sense Interrupt Status
                if (_pendingInterrupts.TryDequeue(out var interrupt)) SetPioResult(interrupt[0], interrupt[1]);
                else PioInvalid();
                break;
            case 0x0A: // Read ID
                ReadIdPio(driveIndex);
                break;
            case 0x05 or 0x06 or 0x09 or 0x0C: // Write / Read (Deleted) Data
                if (!PioReady(driveIndex)) { PioFinish(0x48, 0, 0); return; }
                if (PioOpcode is 0x05 or 0x09 && !PioWritable(driveIndex)) { PioFinish(0x40, 0x02, 0); return; }
                PioStartSector(driveIndex);
                break;
            case 0x0D: // Format Track: CPU podaje SC × (C, H, R, N)
                if (!PioReady(driveIndex)) { PioFinish(0x48, 0, 0); return; }
                if (!PioWritable(driveIndex)) { PioFinish(0x40, 0x02, 0); return; }
                MarkBusy(driveIndex, write: true);
                var total = _pioCommand[3] * 4;
                EnsurePioBuffer(total);
                _pioBufferIndex = 0;
                _overrunCycles = 0;
                _pioPhase = total == 0 ? PioPhase.Idle : PioPhase.Execution;
                if (total == 0) PioFormatDone();
                else StartPioByte(0);
                break;
            default:
                PioInvalid();
                break;
        }
    }

    private void BeginPioSeek(int drive, byte target, byte unit)
    {
        // Seek completion is asynchronous. Firmware must be able to finish sending
        // the command before the interrupt arrives (8272A seek/recalibrate).
        _pioSeekRemaining[drive] = CommandDelayCycles + (long)TrackStepCycles * Math.Abs(_cylinder[drive] - target);
        _pioSeekTarget[drive] = target;
        _pioSeekUnit[drive] = unit;
        _pioSeekMask |= 1 << drive;
    }

    private void SenseDriveStatusPio(int driveIndex)
    {
        byte st3 = PioUnitHead;
        if (driveIndex >= 0)
        {
            if (_cylinder[driveIndex] == 0) st3 |= 0x10;
            if (PioReady(driveIndex)) st3 |= 0x20;
            if (_dskImages[driveIndex] is { } dsk)
            {
                if (dsk.HeadCount > 1) st3 |= 0x08;
                if (!dsk.IsWritable) st3 |= 0x40;
            }
            else if (_images[driveIndex] is { } image)
            {
                if (image.Sides > 1) st3 |= 0x08;
                if (!image.IsWritable) st3 |= 0x40;
            }
        }
        SetPioResult(st3);
    }

    private void ReadIdPio(int driveIndex)
    {
        if (!PioReady(driveIndex)) { SetPioResult((byte)(0x48 | PioUnitHead), 0, 0, 0, 0, 0, 0); return; }
        MarkBusy(driveIndex, write: false);
        if (_images[driveIndex] is { } image)
        {
            int track = _cylinder[driveIndex], side = PioHeadSelect;
            if (track >= image.Tracks) { SetPioResult((byte)(0x40 | PioUnitHead), 1, 0, 0, 0, 0, 0); return; }
            int sectorNumber = image.FirstSector + _readIdIndex[driveIndex]++ % image.GetSectorCount(track, side);
            SetPioResult(PioUnitHead, 0, 0, (byte)track, (byte)side, (byte)sectorNumber, (byte)SizeCode(image.GetSectorSize(track, side, sectorNumber)));
            return;
        }
        var sectors = _dskImages[driveIndex]!.Track(_cylinder[driveIndex], PioHeadSelect)?.Sectors;
        if (sectors is not { Count: > 0 }) { SetPioResult((byte)(0x40 | PioUnitHead), 0x01, 0, 0, 0, 0, 0); return; }
        var sector = sectors[_readIdIndex[driveIndex]++ % sectors.Count];
        SetPioResult(PioUnitHead, 0, 0, sector.C, sector.H, sector.R, sector.N);
    }

    private void PioStartSector(int driveIndex)
    {
        var write = !IsPioReadCommand;
        MarkBusy(driveIndex, write);
        var sectors = _dskImages[driveIndex]?.Track(_cylinder[driveIndex], PioHeadSelect)?.Sectors;
        if (_dskImages[driveIndex] is not null && sectors is not { Count: > 0 }) { PioFinish(0x40, 0x01, 0); return; }

        DskSector? sector = FindPioSector(driveIndex);
        var wrongCylinder = false;
        byte c = _pioCommand[2], h = _pioCommand[3], r = _pioCommand[4], n = _pioCommand[5];
        for (var i = 0; sectors is not null && i < sectors.Count; i++)
        {
            var candidate = sectors[i];
            if (candidate.C == c && candidate.H == h && candidate.R == r && candidate.N == n)
            {
                break;
            }
            if (candidate.R == r && candidate.C != c) wrongCylinder = true;
        }

        if (sector is null)
        {
            byte st2 = wrongCylinder ? (byte)(c == 0xFF ? 0x12 : 0x10) : (byte)0;
            PioFinish(0x40, 0x04, st2);
            return;
        }

        _pioSector = sector;
        var length = n == 0 ? _pioCommand[8] : 128 << Math.Min((int)n, 6);
        EnsurePioBuffer(length);
        if (!write)
        {
            var copyLen = Math.Min(length, sector.Data.Length);
            sector.Data.AsSpan(0, copyLen).CopyTo(_pioBuffer);
            if (copyLen < length) _pioBuffer.AsSpan(copyLen, length - copyLen).Clear();
        }
        _pioBufferIndex = 0;
        _pioPhase = PioPhase.Execution;
        // Po rozpoznaniu ID: MFM gap 2 + synchronizacja i znacznik danych,
        // FM odpowiednio 11 + 6 + 1 bajtów. Zapis żąda danych na początku gap 2.
        var mfm = (_pioCommand[0] & 0x40) != 0;
        StartPioByte(PioByteCycles * (write ? (mfm ? 22 : 11) : (mfm ? 38 : 18)));
    }

    private void PioSectorDone()
    {
        var sector = _pioSector!;
        var driveIndex = PioSelectedDriveIndex;
        if (!IsPioReadCommand) WritePioSector();
        // Błędy CRC zapisane w obrazie (ST1 DE / ST2 DD) i znacznik usuniętych danych niezgodny z poleceniem kończą transfer.
        var deleted = (sector.Status2 & 0x40) != 0;
        byte st1 = (byte)(sector.Status1 & 0x20), st2 = (byte)(sector.Status2 & 0x20);
        if (IsPioReadCommand && deleted != (PioOpcode == 0x0C)) st2 |= 0x40;
        if (IsPioReadCommand && (st1 | st2) != 0)
        {
            PioFinish((byte)((st1 & 0x20) != 0 || (st2 & 0x20) != 0 ? 0x40 : 0x00), st1, st2);
            return;
        }
        if (_pioCommand[4] == _pioCommand[6])
        {
            // CPC/ZX+3 nie podają TC: kontroler próbuje sektora EOT+1 i kończy błędem „end of cylinder”; C+1, R=1 wg tabeli µPD765.
            _pioCommand[2]++;
            _pioCommand[4] = 1;
            PioFinish(0x40, 0x80, 0);
            return;
        }
        _pioCommand[4]++;
        PioStartSector(driveIndex);
    }

    private void WritePioSector()
    {
        var sector = _pioSector!;
        var drive = PioSelectedDriveIndex;
        if (_images[drive] is { } image)
            image.WriteSector(_cylinder[drive], PioHeadSelect, sector.R, _pioBuffer.AsSpan(0, _pioBufferLength));
        else
        {
            _pioBuffer.AsSpan(0, Math.Min(_pioBufferLength, sector.Data.Length)).CopyTo(sector.Data);
            _dskImages[drive]!.MarkChanged();
        }
    }

    private void PioFormatDone()
    {
        var driveIndex = PioSelectedDriveIndex;
        var ids = new List<(byte, byte, byte, byte)>(_pioBufferLength / 4);
        for (var i = 0; i + 3 < _pioBufferLength; i += 4) ids.Add((_pioBuffer[i], _pioBuffer[i + 1], _pioBuffer[i + 2], _pioBuffer[i + 3]));
        if (_dskImages[driveIndex] is { } dsk)
            dsk.FormatTrack(_cylinder[driveIndex], PioHeadSelect, ids, _pioCommand[5]);
        else if (_images[driveIndex] is { } image)
            foreach (var id in ids)
            {
                if (id.Item1 != _cylinder[driveIndex] || id.Item2 != PioHeadSelect
                    || id.Item4 != SizeCode(image.GetSectorSize(id.Item1, id.Item2, id.Item3))
                    || id.Item3 < image.FirstSector || id.Item3 >= image.FirstSector + image.GetSectorCount(id.Item1, id.Item2)) continue;
                byte[] fill = new byte[image.GetSectorSize(id.Item1, id.Item2, id.Item3)];
                Array.Fill(fill, _pioCommand[5]);
                image.WriteSector(id.Item1, id.Item2, id.Item3, fill);
            }
        _readIdIndex[driveIndex] = 0;
        PioFinish(0, 0, 0);
    }

    private void EnsurePioBuffer(int length)
    {
        if (_pioBuffer.Length < length) _pioBuffer = new byte[length];
        _pioBufferLength = length;
    }

    private void PioFinish(byte st0, byte st1, byte st2) =>
        SetPioResult((byte)(st0 | PioUnitHead), st1, st2, _pioCommand[2], _pioCommand[3], _pioCommand[4], _pioCommand[5]);

    private void PioInvalid() => SetPioResult(0x80);

    private void SetPioResult(byte b0)
    {
        _pioResult[0] = b0;
        _pioResultCount = 1;
        _pioResultIndex = 0;
        _overrunCycles = _pioByteDelay = 0;
        _pioByteReady = false;
        _pioPhase = PioPhase.Result;
    }

    private void SetPioResult(byte b0, byte b1)
    {
        _pioResult[0] = b0;
        _pioResult[1] = b1;
        _pioResultCount = 2;
        _pioResultIndex = 0;
        _overrunCycles = _pioByteDelay = 0;
        _pioByteReady = false;
        _pioPhase = PioPhase.Result;
    }

    private void SetPioResult(byte b0, byte b1, byte b2, byte b3, byte b4, byte b5, byte b6)
    {
        _pioResult[0] = b0;
        _pioResult[1] = b1;
        _pioResult[2] = b2;
        _pioResult[3] = b3;
        _pioResult[4] = b4;
        _pioResult[5] = b5;
        _pioResult[6] = b6;
        _pioResultCount = 7;
        _pioResultIndex = 0;
        _overrunCycles = _pioByteDelay = 0;
        _pioByteReady = false;
        _pioPhase = PioPhase.Result;
    }

    private void MarkBusy(int drive, bool write)
    {
        if ((uint)drive >= Drives) return;
        Volatile.Write(ref _lastBusyWrite[drive], write);
        Volatile.Write(ref _lastBusyClock[drive], _clock);
    }
}
