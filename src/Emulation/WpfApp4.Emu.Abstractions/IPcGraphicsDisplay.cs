namespace WpfApp4.Emu.Abstractions;

/// <summary>IBM PC graphics adapter that copies an indexed-colour raster to the host display.</summary>
public interface IPcGraphicsDisplay : IPcMachineDisplay
{
    bool IsGraphics { get; }

    /// <summary>Obraz idzie przez raster indeksów (<see cref="CopyGraphicsFrameTo"/>): grafika albo tekst renderowany z fontu w pamięci karty (VGA).</summary>
    bool RendersRaster => IsGraphics;

    /// <summary>Tryb tekstowy 40 kolumn: siatka 80×25 zawiera każdą komórkę dwa razy, a wyświetlacz ma narysować jeden glif rozciągnięty na obie kolumny.</summary>
    bool IsWideText => false;
    int RasterWidth { get; }
    int RasterHeight { get; }
    long CopyGraphicsFrameTo(Span<byte> indices);
}
