// Port z E:\emulators\cpu-vibe-001\src\Cpu.Pet\Devices (projekt uzytkownika): CbmDos/PetIeeeDiskDrive.cs.

using WpfApp4.Emu.Abstractions;
using System.Diagnostics;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;

/// <summary>
/// Stacja dysków na magistrali IEEE-488 (CBM DOS) z obrazem D64, D80 (tylko odczyt) albo plikiem PRG jako dyskietką
/// z jednym programem (tylko odczyt): urządzenie 8 dla KERNAL-a PET-a i napęd dla GUI.
/// </summary>
public sealed class PetIeeeDiskDrive : IIeeeDevice, IFloppyDrive
{
    private static readonly FloppyFormat D64Format = new("pet-d64", "Commodore CBM DOS 170 KB (D64)", new DiskGeometry(35, 1, 21, 256, FirstSector: 0), "*.d64");
    private static readonly FloppyFormat D80Format = new("pet-d80", "Commodore 8050 CBM DOS 533 KB (D80)", new DiskGeometry(77, 1, 29, 256, FirstSector: 0), "*.d80", D80Image.FileSize);
    private readonly CbmDosEngine _engine = new();
    private FloppyFormat? _format;
    private string? _imagePath;
    private bool _writable;
    private MediaFileVersion? _version;
    private bool _unsaved;
    private long _activityUntil;
    private int _activityKind;

    public PetIeeeDiskDrive(int deviceNumber)
    {
        PrimaryAddress = deviceNumber;
        _engine.Modified = () =>
        {
            _unsaved = true;
            _ = TryPersist();
        };
    }

    public int PrimaryAddress { get; }

    public CbmDosEngine Engine => _engine;

    /// <summary>Obraz dyskietki (do podglądu i testów).</summary>
    public ICbmDosImage? Image => _engine.Image;

    public bool DataAvailable => _engine.DataAvailable;

    public bool Eoi => _engine.EoiPending;

    public string Label => $"{PrimaryAddress}:";

    public IReadOnlyList<FloppyFormat> Formats { get; } = [D64Format, D80Format];

    public bool HasDisk => Image is not null;

    public string? ImageName { get; private set; }

    public FloppyFormat? Format => Image is null ? null : _format;

    public bool IsWritable => Image is not null && _writable;

    public DriveActivity Activity => Stopwatch.GetTimestamp() < Interlocked.Read(ref _activityUntil)
        ? (DriveActivity)Volatile.Read(ref _activityKind)
        : DriveActivity.Idle;

    public void OpenName(byte channel)
    {
        Mark(DriveActivity.Write);
        _engine.OpenName(channel);
    }

    public void SelectChannel(byte channel) => _engine.SelectChannel(channel);

    public void EndTransfer() => _engine.EndTransfer();

    public void CloseFile(byte channel) => _engine.CloseFile(channel);

    public void ResetChannels() => _engine.ResetChannels();

    public void Write(byte data) => _engine.ReceiveByte(data);

    public bool TryRead(out byte data)
    {
        Mark(DriveActivity.Read);
        return _engine.TryGetByte(out data);
    }

    public string? ImagePath => _imagePath;

    public void Insert(string path, bool writable)
    {
        var extension = System.IO.Path.GetExtension(path);
        var bytes = File.ReadAllBytes(path);
        var isPrg = string.Equals(extension, ".prg", StringComparison.OrdinalIgnoreCase);
        var isD80 = string.Equals(extension, ".d80", StringComparison.OrdinalIgnoreCase);
        // Najpierw nowy obraz: błędny plik nie może wysunąć dyskietki, która jest w stacji.
        ICbmDosImage image = isD80
            ? D80Image.Load(bytes)
            : new D64DosImage(isPrg ? D64Image.FromPrg(System.IO.Path.GetFileName(path), bytes) : new D64Image(bytes));
        Eject();
        _format = isD80 ? D80Format : D64Format;
        _writable = writable && !isD80 && !isPrg; // obraz z PRG nie może nadpisać pliku PRG
        _imagePath = isPrg ? null : System.IO.Path.GetFullPath(path);
        _version = _writable ? MediaFileVersion.Of(_imagePath!) : null;
        ImageName = System.IO.Path.GetFileName(path);
        _engine.Writable = _writable;
        _engine.AttachImage(image);
    }

    /// <exception cref="IOException">Zmian nie da się zapisać do pliku; dyskietka zostaje w stacji.</exception>
    public void Eject()
    {
        if (_unsaved && !TryPersist())
        {
            throw new IOException($"The disk image {ImageName} cannot be written.");
        }

        _imagePath = null;
        _format = null;
        _writable = false;
        ImageName = null;
        _engine.Writable = false;
        _engine.DetachImage();
    }

    /// <summary>Zapis zmian z powrotem do pliku .d64. Nieudany zapis nie zatrzymuje emulacji; Eject spróbuje ponownie.</summary>
    private bool TryPersist()
    {
        if (!_writable || Image is not D64DosImage disk || _imagePath is null) return false;
        try
        {
            var target = _version!.PathToWrite(_imagePath);
            disk.Image.Save(target);
            _version.Wrote(_imagePath, target);
            _imagePath = target;
            ImageName = System.IO.Path.GetFileName(target);
            _unsaved = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void Mark(DriveActivity activity)
    {
        Volatile.Write(ref _activityKind, (int)activity);
        Interlocked.Exchange(ref _activityUntil, Stopwatch.GetTimestamp() + (Stopwatch.Frequency / 5));
    }
}
