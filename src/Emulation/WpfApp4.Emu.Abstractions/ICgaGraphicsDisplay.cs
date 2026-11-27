namespace WpfApp4.Emu.Abstractions;

/// <summary>
/// Wyświetlacz z trybami graficznymi IBM CGA (320×200 w 4 kolorach, 640×200 w 2 kolorach). Klatka graficzna jest zawsze rastrem
/// 640×200 z indeksami kolorów RGBI (0–15), więc tryb 320×200 ma piksele podwojone poziomo (monitor 5153 pokazuje oba tryby w tym samym rastrze).
/// </summary>
public interface ICgaGraphicsDisplay : IPcGraphicsDisplay
{
    public const int GraphicsWidth = 640;
    public const int GraphicsHeight = 200;

}
