namespace WpfApp4.Emu.Abstractions;

/// <summary>Text cells and colors copied from the C64's VIC-II view for its terminal monitor.</summary>
public interface IC64MachineDisplay : IMachineDisplay
{
    ReadOnlySpan<byte> Colors { get; }
    byte BorderColor { get; }
    byte BackgroundColor { get; }

    /// <summary>Tryb bitmapowy lub sprite'y: ekran trzeba pokazać rastrem VIC (<see cref="CopyRasterTo"/>), a nie komórkami tekstu.</summary>
    bool RasterActive => false;

    /// <summary>Kopiuje pełną klatkę VIC (z ramką) jako indeksy kolorów 0-15 i zwraca jej wersję; rozmiar bufora = rozmiar klatki.</summary>
    long CopyRasterTo(Span<byte> colorIndices) => 0;

    /// <summary>Rozmiar klatki rastra w pikselach.</summary>
    (int Width, int Height) RasterSize => (0, 0);

    long CopyFrameTo(Span<byte> screenCodes, Span<byte> colors, Span<byte> cellModes, Span<byte> cellBackgrounds,
        out byte borderColor, out byte backgroundColor, out byte multicolor1, out byte multicolor2, out bool lowerCaseCharset);
}
