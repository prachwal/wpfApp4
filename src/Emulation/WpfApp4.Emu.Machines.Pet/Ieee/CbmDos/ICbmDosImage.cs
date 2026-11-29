using WpfApp4.Emu.Machines.Commodore;

namespace WpfApp4.Emu.Machines.Pet.Ieee.CbmDos;

/// <summary>Obraz dyskietki widziany przez CBM DOS. Zapis obsługuje tylko D64 (<see cref="D64DosImage"/>).</summary>
public interface ICbmDosImage
{
    IReadOnlyList<D64Image.Entry> DirectoryEntries();

    byte[] ReadFile(D64Image.Entry entry);

    byte[] DirectoryListing();
}

/// <summary>D64 jako dyskietka CBM DOS; sam format obsługuje wspólny <see cref="D64Image"/>.</summary>
public sealed class D64DosImage(D64Image image) : ICbmDosImage
{
    public D64Image Image { get; } = image;

    public IReadOnlyList<D64Image.Entry> DirectoryEntries() => Image.DirectoryEntries();

    public byte[] ReadFile(D64Image.Entry entry) => Image.ReadFile(entry);

    public byte[] DirectoryListing() => Image.DirectoryListing();
}
