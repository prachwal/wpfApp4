using System.Collections.Concurrent;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>
/// Kontroler dysku twardego XT-IDE (rev. 2) pod ISA 8-bitowe: rejestry ATA pod 0x300–0x30E ze zamienionymi liniami A0/A3
/// (jak w XTIDE Universal BIOS: IdeIO.asm, g_rgbSwapA0andA3fromIdeRegisterIndex), osobny rejestr wysokiego bajtu danych pod 0x301
/// i kontrolny pod 0x506. Model jest synchroniczny: efekt polecenia dzieje się przy zapisie rejestru komendy, a sterownik ROM-u
/// odpytuje bity DRDY/DRQ/ERR (bez IRQ i DMA). Obsługuje READ/WRITE SECTORS, IDENTIFY oraz polecenia no-op (RECALIBRATE, SEEK,
/// INITIALIZE DEVICE PARAMETERS, SET FEATURES). Jeden napęd (master).
/// </summary>
// perf-todo: T12.03 kopia z wpf-app; In/Out/Advance obsługują jeden bajt na dostęp ATA, bez alokacji (ConcurrentQueue tylko przy wymianie nośnika). Brak pomiaru przed/po.
public sealed class XtIdeController : IPortMapped, IHardDiskController
{
    public const ushort BasePort = 0x300;
    private const byte Drdy = 0x40, Drq = 0x08, Err = 0x01;
    private const int Words = RawHardDiskImage.SectorSize / 2;

    private readonly ushort[] _sector = new ushort[Words];
    private readonly ConcurrentQueue<IHardDiskImage?> _pendingMedia = new();
    private readonly long _activityHoldCycles;
    private IHardDiskImage? _disk;
    private byte _error, _sectorCount, _lbaLow, _lbaMid, _lbaHigh, _driveHead, _status = Drdy;
    private int _wordIndex, _sectorsRemaining;
    private ushort _currentWord;
    private byte? _writeLow, _writeHigh;
    private Phase _phase;
    private long _clock, _lastBusyClock = long.MinValue / 2;
    private bool _lastWasWrite;

    // Bramka faz: bez niej zbłąkany zapis do rejestru danych mógłby trafić na dysk pod losowym LBA.
    private enum Phase { Idle, Reading, Writing }

    public XtIdeControllerState CaptureState()
    {
        ApplyPendingMedia();
        IHardDiskImage? disk = _disk;
        RawHardDiskImage? raw = disk as RawHardDiskImage;
        FileInfo? file = raw is null ? null : new FileInfo(raw.FilePath);
        return new((ushort[])_sector.Clone(), _error, _sectorCount, _lbaLow, _lbaMid, _lbaHigh, _driveHead, _status,
            _wordIndex, _sectorsRemaining, _currentWord, _writeLow, _writeHigh, (int)_phase, _clock, _lastBusyClock,
            _lastWasWrite, disk is not null, disk?.Cylinders ?? 0, disk?.Heads ?? 0, disk?.SectorsPerTrack ?? 0,
            disk?.TotalSectors ?? 0, raw?.FilePath, file?.Length ?? 0, file?.LastWriteTimeUtc.Ticks ?? 0);
    }

    public void RestoreState(XtIdeControllerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ApplyPendingMedia();
        IHardDiskImage? disk = _disk;
        RawHardDiskImage? raw = disk as RawHardDiskImage;
        FileInfo? file = raw is null ? null : new FileInfo(raw.FilePath);
        if (state.Sector.Length != Words || state.WordIndex is < 0 or > Words || state.SectorsRemaining is < 0 or > 256 ||
            (uint)state.Phase > (uint)Phase.Writing || state.Clock < 0 || state.HasDisk != (disk is not null) ||
            (disk is not null && (state.DiskCylinders != disk.Cylinders || state.DiskHeads != disk.Heads ||
                state.DiskSectorsPerTrack != disk.SectorsPerTrack || state.DiskTotalSectors != disk.TotalSectors ||
                raw is null || !string.Equals(state.DiskPath, raw.FilePath, StringComparison.OrdinalIgnoreCase) ||
                file?.Length != state.DiskLength || file?.LastWriteTimeUtc.Ticks != state.DiskLastWriteTimeUtcTicks)))
            throw new InvalidDataException("Stan XT-IDE nie pasuje do kontrolera lub podłączonego dysku.");
        state.Sector.CopyTo(_sector, 0);
        _error = state.Error; _sectorCount = state.SectorCount; _lbaLow = state.LbaLow; _lbaMid = state.LbaMid;
        _lbaHigh = state.LbaHigh; _driveHead = state.DriveHead; _status = state.Status;
        _wordIndex = state.WordIndex; _sectorsRemaining = state.SectorsRemaining; _currentWord = state.CurrentWord;
        _writeLow = state.WriteLow; _writeHigh = state.WriteHigh; _phase = (Phase)state.Phase;
        _clock = state.Clock; _lastBusyClock = state.LastBusyClock; _lastWasWrite = state.LastWasWrite;
    }

    public XtIdeController(long cpuClockHz)
    {
        _activityHoldCycles = cpuClockHz / 8;
        Drive = new HardDrive(this, "C:");
    }

    /// <summary>Dysk C: (master) tego kontrolera; obraz montuje sesja maszyny.</summary>
    public HardDrive Drive { get; }

    public string Name => "XT-IDE";

    /// <summary>Rejestry ATA 300h–30Eh i rejestr kontrolny 506h.</summary>
    IReadOnlyList<PortRange> IPortMapped.Ports => [new(0x300, 0x30E), new(0x506, 0x506)];

    public static ReadOnlySpan<ushort> Ports => [0x300, 0x301, 0x302, 0x304, 0x306, 0x308, 0x30A, 0x30C, 0x30E, 0x506];

    public static bool Handles(ushort port) => port is >= 0x300 and <= 0x30E || port == 0x506;

    public void QueueMedia(IHardDiskImage? image) => _pendingMedia.Enqueue(image);

    public DriveActivity GetActivity()
    {
        if (Volatile.Read(ref _clock) - Volatile.Read(ref _lastBusyClock) >= _activityHoldCycles) return DriveActivity.Idle;
        return Volatile.Read(ref _lastWasWrite) ? DriveActivity.Write : DriveActivity.Read;
    }

    public void Advance(long cycles)
    {
        ApplyPendingMedia();
        Volatile.Write(ref _clock, _clock + cycles);
    }

    /// <summary>Podpina kolejkę nośników; poprzedni obraz zamykany jest tu (zapis i zwolnienie pliku). Wywoływane z Advance albo z wątku sesji pod jej blokadą, gdy emulacja stoi.</summary>
    public void ApplyPendingMedia()
    {
        while (_pendingMedia.TryDequeue(out var image))
        {
            var previous = _disk;
            _disk = image;
            _phase = Phase.Idle;
            _status = Drdy;
            if (!ReferenceEquals(previous, image)) previous?.Dispose();
        }
    }

    public void Reset()
    {
        _phase = Phase.Idle; _status = Drdy; _error = 0; _sectorCount = _lbaLow = _lbaMid = _lbaHigh = _driveHead = 0;
        _writeLow = _writeHigh = null; _wordIndex = 0; _sectorsRemaining = 0;
    }

    public byte In(ushort port) => port switch
    {
        0x300 => ReadDataLow(),
        0x301 => (byte)(_currentWord >> 8),
        0x302 => _sectorCount,
        0x304 => _lbaMid,
        0x306 => _driveHead,
        0x308 => _error,
        0x30A => _lbaLow,
        0x30C => _lbaHigh,
        0x30E or 0x506 => _status,
        _ => 0xFF
    };

    public void Out(ushort port, byte value)
    {
        switch (port)
        {
            case 0x300: WriteData(ref _writeLow, value); break;
            case 0x301: WriteData(ref _writeHigh, value); break;
            case 0x302: _sectorCount = value; break;
            case 0x304: _lbaMid = value; break;
            case 0x306: _driveHead = value; break;
            case 0x30A: _lbaLow = value; break;
            case 0x30C: _lbaHigh = value; break;
            case 0x30E: Command(value); break;
        }
    }

    private int SectorsRequested => _sectorCount == 0 ? 256 : _sectorCount;

    private byte ReadDataLow()
    {
        if (_phase != Phase.Reading || _wordIndex >= Words) return 0;
        _currentWord = _sector[_wordIndex++];
        if (_wordIndex >= Words) CompleteSector();
        return (byte)_currentWord;
    }

    private void WriteData(ref byte? half, byte value)
    {
        if (_phase != Phase.Writing) return;
        half = value;
        if (_writeLow is null || _writeHigh is null) return;
        if (_wordIndex < Words) _sector[_wordIndex++] = (ushort)((_writeHigh.Value << 8) | _writeLow.Value);
        _writeLow = _writeHigh = null;
        if (_wordIndex >= Words) CompleteSector();
    }

    private void Command(byte command)
    {
        switch (command)
        {
            case 0x20: BeginRead(); break;
            case 0x30: BeginWrite(); break;
            case 0xEC: BeginIdentify(); break;
            case 0x10 or 0x70 or 0x91 or 0xEF: _phase = Phase.Idle; _status = Drdy; break;
            default: Fail(0x04); break; // Aborted command
        }
    }

    private void Fail(byte error)
    {
        _phase = Phase.Idle; _error = error; _status = Drdy | Err;
    }

    private void Touch(bool write)
    {
        Volatile.Write(ref _lastWasWrite, write);
        Volatile.Write(ref _lastBusyClock, _clock);
    }

    private long Lba()
    {
        if ((_driveHead & 0x40) != 0) return (uint)(_lbaLow | (_lbaMid << 8) | (_lbaHigh << 16)) | ((long)(_driveHead & 0x0F) << 24);
        var disk = _disk!;
        var cylinder = _lbaMid | (_lbaHigh << 8);
        return (((long)cylinder * disk.Heads) + (_driveHead & 0x0F)) * disk.SectorsPerTrack + (_lbaLow - 1);
    }

    private bool LoadSectorForRead()
    {
        var disk = _disk;
        var lba = disk is null ? -1 : Lba();
        if (disk is null || lba < 0 || lba >= disk.TotalSectors) { Fail(0x10); return false; } // ID not found
        Span<byte> bytes = stackalloc byte[RawHardDiskImage.SectorSize];
        disk.ReadSector(lba, bytes);
        for (var i = 0; i < Words; i++) _sector[i] = (ushort)(bytes[i * 2] | (bytes[(i * 2) + 1] << 8));
        _wordIndex = 0;
        return true;
    }

    private void BeginRead()
    {
        Touch(write: false);
        _phase = Phase.Reading;
        _sectorsRemaining = SectorsRequested;
        if (LoadSectorForRead()) _status = Drdy | Drq;
    }

    private void BeginWrite()
    {
        Touch(write: true);
        if (_disk is not { IsWritable: true }) { Fail(0x04); return; }
        _phase = Phase.Writing;
        _sectorsRemaining = SectorsRequested;
        _wordIndex = 0;
        _writeLow = _writeHigh = null;
        _status = Drdy | Drq;
    }

    private void CompleteSector()
    {
        if (_phase == Phase.Writing)
        {
            var disk = _disk;
            var lba = Lba();
            if (disk is { IsWritable: true } && lba >= 0 && lba < disk.TotalSectors)
            {
                Span<byte> bytes = stackalloc byte[RawHardDiskImage.SectorSize];
                for (var i = 0; i < Words; i++) { bytes[i * 2] = (byte)_sector[i]; bytes[(i * 2) + 1] = (byte)(_sector[i] >> 8); }
                disk.WriteSector(lba, bytes);
            }
            else { Fail(0x10); return; }
        }

        Touch(_phase == Phase.Writing);
        _lbaLow++; // kolejny sektor (CHS: numer sektora; przy LBA wystarczy dla transferów w obrębie 256 sektorów)
        if (--_sectorsRemaining <= 0) { _phase = Phase.Idle; _status = Drdy; return; }
        if (_phase == Phase.Writing) { _wordIndex = 0; _status = Drdy | Drq; }
        else if (LoadSectorForRead()) _status = Drdy | Drq;
    }

    private void BeginIdentify()
    {
        var disk = _disk;
        if (disk is null) { Fail(0x04); return; }
        Touch(write: false);
        var total = disk.TotalSectors;
        Array.Clear(_sector);
        _sector[1] = (ushort)disk.Cylinders;
        _sector[3] = (ushort)disk.Heads;
        _sector[6] = (ushort)disk.SectorsPerTrack;
        WriteIdentifyString(27, "WPFAPP VIRTUAL HDD                     ");
        _sector[49] = 1 << 9; // LBA
        _sector[53] = 1;
        _sector[54] = (ushort)disk.Cylinders; _sector[55] = (ushort)disk.Heads; _sector[56] = (ushort)disk.SectorsPerTrack;
        _sector[57] = (ushort)total; _sector[58] = (ushort)(total >> 16);
        _sector[60] = (ushort)total; _sector[61] = (ushort)(total >> 16);
        _wordIndex = 0;
        _phase = Phase.Reading;
        _sectorsRemaining = 0; // jeden blok, bez kontynuacji
        _status = Drdy | Drq;
    }

    private void WriteIdentifyString(int offset, string text)
    {
        for (var i = 0; i < text.Length / 2; i++) _sector[offset + i] = (ushort)((text[i * 2] << 8) | text[(i * 2) + 1]); // bajty zamienione w słowie
    }
}

public sealed record XtIdeControllerState(ushort[] Sector, byte Error, byte SectorCount, byte LbaLow, byte LbaMid,
    byte LbaHigh, byte DriveHead, byte Status, int WordIndex, int SectorsRemaining, ushort CurrentWord,
    byte? WriteLow, byte? WriteHigh, int Phase, long Clock, long LastBusyClock, bool LastWasWrite, bool HasDisk,
    int DiskCylinders, int DiskHeads, int DiskSectorsPerTrack, long DiskTotalSectors, string? DiskPath,
    long DiskLength, long DiskLastWriteTimeUtcTicks);

/// <summary>Kontroler dysku twardego z wymienialnym nośnikiem i lampką.</summary>
public interface IHardDiskController
{
    void QueueMedia(IHardDiskImage? image);
    /// <summary>Podpina kolejkowane nośniki od razu (zamykając poprzednie); wołać tylko, gdy emulacja nie działa.</summary>
    void ApplyPendingMedia();
    /// <summary>Nośnik dla napędu o danym numerze; kontrolery z jednym napędem używają tylko napędu 0.</summary>
    void QueueMedia(int drive, IHardDiskImage? image) => QueueMedia(image);
    DriveActivity GetActivity();
    /// <summary>Aktywność wskazanego napędu (lampka); kontrolery z jednym napędem zwracają ogólną.</summary>
    DriveActivity GetActivity(int drive) => GetActivity();
}

/// <summary>Dysk twardy podłączony do kontrolera; niezależny od typu kontrolera i maszyny.</summary>
public sealed class HardDrive(IHardDiskController controller, string label, int drive = 0) : IDisposable
{
    private volatile IHardDiskImage? _image;

    public string Label => label;
    public bool HasDisk => _image is not null;
    public string? ImageName { get; private set; }
    public string? Description { get; private set; }
    public bool IsWritable => _image?.IsWritable ?? false;
    /// <summary>Geometria włożonego obrazu (C/H/S); null bez obrazu.</summary>
    public (int Cylinders, int Heads, int SectorsPerTrack)? Geometry => _image is { } image ? (image.Cylinders, image.Heads, image.SectorsPerTrack) : null;
    public DiskGeometryWarning GeometryWarnings => _image is RawHardDiskImage raw ? raw.GeometryWarnings : DiskGeometryWarning.None;
    public DriveActivity Activity => controller.GetActivity(drive);

    public void Insert(string path, bool writable) => Attach(RawHardDiskImage.Open(path, writable), Path.GetFileName(path));

    public void Attach(IHardDiskImage image, string? name)
    {
        ArgumentNullException.ThrowIfNull(image);
        _image = image; ImageName = name;
        Description = $"{image.TotalSectors * RawHardDiskImage.SectorSize / 1_048_576.0:0.#} MB · C/H/S {image.Cylinders}/{image.Heads}/{image.SectorsPerTrack}";
        controller.QueueMedia(drive, image);
    }

    /// <summary>Wyjmuje obraz i od razu zamyka plik (kontroler zamyka poprzedni obraz przy podpięciu kolejki). Wołane pod blokadą sesji, gdy emulacja stoi.</summary>
    public void Eject()
    {
        _image = null; ImageName = null; Description = null;
        controller.QueueMedia(drive, null);
        controller.ApplyPendingMedia();
    }

    /// <summary>Zwalnia plik obrazu po zatrzymaniu maszyny (inaczej kolejny start nie otworzy go do zapisu).</summary>
    public void Dispose() => _image?.Dispose();
}
