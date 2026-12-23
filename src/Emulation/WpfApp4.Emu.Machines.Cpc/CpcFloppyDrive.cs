using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Cpc;

/// <summary>
/// Napęd 3″ CPC (A: albo B:) dla GUI: obraz DSK (standard/extended) wkładany do <see cref="Fdc765"/> przez kolejkę wątku emulacji.
/// Obraz z zapisem jest zapisywany do pliku po każdej zmianie sektora (cały plik).
/// </summary>
// ponytail: zapis całego pliku (~200 KB) po każdym Write Data; bufor + zapis przy wysunięciu, gdy będzie za wolno.
public sealed class CpcFloppyDrive(Fdc765 fdc, int index, string label) : IFloppyDrive
{
    /// <summary>Opisowy: AMSDOS DATA 40 × 9 × 512 B (ID C1–C9); rzeczywista geometria pochodzi z pliku DSK.</summary>
    public static readonly FloppyFormat DskFormat = new("cpc-dsk", "Amstrad CPC DSK (178 KB)", new(40, 1, 9, 512, FirstSector: 0xC1), "*.dsk");

    private volatile DskImage? _image;

    public string Label => label;
    public IReadOnlyList<FloppyFormat> Formats { get; } = [DskFormat];
    public bool HasDisk => _image is not null;
    public string? ImageName { get; private set; }
    public FloppyFormat? Format => HasDisk ? DskFormat : null;
    public bool IsWritable => _image?.IsWritable ?? false;
    public DriveActivity Activity => fdc.GetActivity(index);
    public string? DriveStandard => "3″ · 180 KB";

    public void Insert(string path, bool writable)
    {
        var image = DskImage.Load(File.ReadAllBytes(path), writable);
        var file = Path.GetFullPath(path);
        var version = MediaFileVersion.Of(file);
        image.Changed = () =>
        {
            if (!image.IsWritable) return;
            var target = version.PathToWrite(file);
            File.WriteAllBytes(target, image.Save());
            version.Wrote(file, target);
            file = target;
            ImagePath = target;
            ImageName = Path.GetFileName(target);
        };
        ImagePath = file;
        _image = image;
        ImageName = Path.GetFileName(path);
        fdc.QueueDisk(index, image);
    }

    public string? ImagePath { get; private set; }

    public bool SetWritable(bool writable)
    {
        if (_image is not { } image) return false;
        image.SetWritable(writable);
        return true;
    }

    public void Eject()
    {
        ImagePath = null;
        _image = null;
        ImageName = null;
        fdc.QueueDisk(index, null);
    }
}
