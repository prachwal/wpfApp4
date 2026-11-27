namespace WpfApp4.Emu.Abstractions;

/// <summary>
/// Wyświetlacz VGA z 256-kolorowym DAC: indeksy klatki graficznej (<see cref="IPcGraphicsDisplay.CopyGraphicsFrameTo"/>)
/// są już indeksami DAC, a paleta z tej metody zamienia je na kolory.
/// </summary>
public interface IPcDacDisplay : IPcGraphicsDisplay
{
    /// <summary>Kopiuje 256 wpisów DAC jako ARGB (składowe 6-bitowe rozwinięte do 8 bitów). Zmiana palety podnosi <see cref="IMachineDisplay.FrameVersion"/>.</summary>
    void CopyDacPaletteTo(Span<uint> argb);
}
