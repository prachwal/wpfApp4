namespace WpfApp4.Emu.Devices.Fdc;

/// <summary>Stan lampki napędu (dyskietki lub dysku twardego).</summary>
public enum DriveActivity { Idle, Read, Write }

/// <summary>Standard fizycznego formatu dyskietki. Niezależny od maszyny — napęd deklaruje, które formaty przyjmuje.</summary>
public sealed record FloppyFormat(string Id, string Name, DiskGeometry Geometry, string Extensions = "*.img;*.ima;*.dsk;*.raw;*.bin", long? ImageSizeOverride = null)
{
    public long ImageSize => ImageSizeOverride ?? (long)Geometry.Tracks * Geometry.Sides * Geometry.SectorsPerTrack * Geometry.SectorSize;
}

public static class FloppyFormats
{
    public static readonly FloppyFormat KayproIISsdd = new("kaypro-ii", "Kaypro II 200 KB (SS/DD)", new(40, 1, 10, 512, FirstSector: 0));
    public static readonly FloppyFormat Kaypro4Dsdd = new("kaypro-4", "Kaypro 4 800 KB (DS/DD)", new(80, 2, 10, 512, FirstSector: 0));
    public static readonly FloppyFormat Ibm160 = new("ibm-160", "IBM PC 160 KB (5.25\" SS)", new(40, 1, 8, 512));
    public static readonly FloppyFormat Ibm180 = new("ibm-180", "IBM PC 180 KB (5.25\" SS)", new(40, 1, 9, 512));
    public static readonly FloppyFormat Ibm320 = new("ibm-320", "IBM PC 320 KB (5.25\" DS)", new(40, 2, 8, 512));
    public static readonly FloppyFormat Ibm360 = new("ibm-360", "IBM PC 360 KB (5.25\" DS)", new(40, 2, 9, 512));
    public static readonly FloppyFormat Ibm720 = new("ibm-720", "IBM PC 720 KB (3.5\" DD)", new(80, 2, 9, 512));
    public static readonly FloppyFormat Ibm1200 = new("ibm-1200", "IBM AT 1.2 MB (5.25\" HD)", new(80, 2, 15, 512));
    public static readonly FloppyFormat Ibm1440 = new("ibm-1440", "IBM PC 1.44 MB (3.5\" HD)", new(80, 2, 18, 512));
    public static readonly FloppyFormat Trs80Ssdd = new("trs80-sssd", "TRS-80 87.5 KB (SS/SD)", new(35, 1, 10, 256, FirstSector: 0));

    public static IReadOnlyList<FloppyFormat> All { get; } =
        [KayproIISsdd, Kaypro4Dsdd, Ibm160, Ibm180, Ibm320, Ibm360, Ibm720, Ibm1200, Ibm1440, Trs80Ssdd];

    public static IReadOnlyList<FloppyFormat> IbmPcXt { get; } = [Ibm160, Ibm180, Ibm320, Ibm360];
    public static IReadOnlyList<FloppyFormat> IbmPcAt { get; } = [Ibm160, Ibm180, Ibm320, Ibm360, Ibm720, Ibm1200, Ibm1440];
    public static IReadOnlyList<FloppyFormat> IbmPc { get; } = IbmPcAt;

    /// <summary>Formaty RAW różnią się rozmiarem pliku, więc rozmiar jednoznacznie wskazuje format.</summary>
    public static FloppyFormat? Detect(long length, IEnumerable<FloppyFormat> allowed) =>
        allowed.FirstOrDefault(format => format.ImageSize == length);
}

/// <summary>Widok napędu dla GUI; wywołania mogą pochodzić z wątku UI, a nie z wątku emulacji.</summary>
public interface IFloppyDrive
{
    string Label { get; }
    IReadOnlyList<FloppyFormat> Formats { get; }
    bool HasDisk { get; }
    string? ImageName { get; }
    FloppyFormat? Format { get; }
    bool IsWritable { get; }
    DriveActivity Activity { get; }
    /// <summary>Standard napędu (np. „5,25″ · 1,2 MB”) niezależny od włożonej dyskietki; null, gdy nieznany.</summary>
    string? DriveStandard => null;
    /// <summary>The image file behind the disk; null for none and for an image that has no file.</summary>
    string? ImagePath { get; }
    void Insert(string path, bool writable);
    void Eject();
}

/// <summary>Kontroler dyskietek (WD1793, µPD765…) z napędami; zmiany nośnika trafiają do kolejki wątku emulacji.</summary>
public interface IFloppyController
{
    void QueueMedia(int drive, IDiskImage? image);
    DriveActivity GetActivity(int drive);
}

/// <summary>Jeden napęd podłączony do kontrolera; niezależny od typu kontrolera i maszyny.</summary>
public sealed class FloppyDrive(IFloppyController controller, int index, string label, IReadOnlyList<FloppyFormat> formats) : IFloppyDrive
{
    private volatile IDiskImage? _image;

    public string Label => label;
    public string? DriveStandard { get; init; }
    public IReadOnlyList<FloppyFormat> Formats => formats;
    public bool HasDisk => _image is not null;
    public string? ImageName { get; private set; }
    public FloppyFormat? Format { get; private set; }
    public bool IsWritable => _image?.IsWritable ?? false;
    /// <summary>The raw image file behind the disk, or null; it moves when the image carries on in a new file.</summary>
    public string? ImagePath => (_image as RawDiskImage)?.FilePath;
    public DriveActivity Activity => controller.GetActivity(index);

    public void Insert(string path, bool writable)
    {
        var length = new FileInfo(path).Length;
        var format = FloppyFormats.Detect(length, formats)
            ?? throw new InvalidDataException(
                $"Rozmiar obrazu {length} B nie pasuje do żadnego formatu tego napędu ({string.Join(", ", formats.Select(static f => f.Name))}).");
        Attach(RawDiskImage.Open(path, format.Geometry, writable), Path.GetFileName(path), format);
    }

    /// <summary>Podpina gotowy obraz (np. z konfiguracji); <paramref name="format"/> jest opisowy.</summary>
    public void Attach(IDiskImage image, string? name, FloppyFormat? format = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        _image = image; ImageName = name; Format = format;
        controller.QueueMedia(index, image);
    }

    public bool SetWritable(bool writable)
    {
        if (ImagePath is not { } path || Format is null) return false;
        if (IsWritable == writable) return true;
        Attach(RawDiskImage.Open(path, Format.Geometry, writable), ImageName, Format);
        return true;
    }

    public void Eject()
    {
        _image = null; ImageName = null; Format = null;
        controller.QueueMedia(index, null);
    }
}

/// <summary>Zestaw napędów maszyny (A:, B: …); GUI znajduje go w słowniku urządzeń maszyny.</summary>
public sealed class FloppyDriveSet(IReadOnlyList<IFloppyDrive> drives) : WpfApp4.Emu.Abstractions.IDevice
{
    public string Name => "Floppy drives";
    public IReadOnlyList<IFloppyDrive> Drives => drives;
    public void Reset() { }
    public void Advance(long cycles) { }
}
