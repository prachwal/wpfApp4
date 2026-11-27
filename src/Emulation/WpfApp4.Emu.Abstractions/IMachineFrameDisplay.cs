namespace WpfApp4.Emu.Abstractions;

/// <summary>
/// Obraz maszyny jako klatka ARGB (obszar znaków wraz z ramką), kopiowana do monitora hosta.
/// </summary>
public interface IMachineFrameDisplay : IMachineDisplay
{
    /// <summary>Rozmiar klatki (szerokość, wysokość) w pikselach.</summary>
    (int Width, int Height) FrameSize { get; }

    /// <summary>Kopiuje ostatnią klatkę (ARGB) i zwraca jej wersję; bufor musi mieć rozmiar <see cref="FrameSize"/>.</summary>
    long CopyFrameTo(Span<uint> argb);
}

/// <summary>
/// Ten sam obraz z znacznikiem rodziny maszyny: to <typeparamref name="TMachine"/> (a nie osobny pusty interfejs)
/// mówi hostowi, który monitor i szablon zakładki dobrać. Zobacz <see cref="Vic20Frame"/>, <see cref="Plus4Frame"/>, <see cref="PetFrame"/>.
/// </summary>
/// <typeparam name="TMachine">Znacznik rodziny obrazu.</typeparam>
public interface IMachineFrameDisplay<TMachine> : IMachineFrameDisplay where TMachine : struct;

/// <summary>Połączenie wideo używane przy generowaniu ramki Atari 8-bit.</summary>
public enum AtariVideoConnection
{
    Rgb,
    SVideo,
    Composite
}

/// <summary>Maszyna może generować obraz z uwzględnieniem połączenia wideo Atari.</summary>
public interface IAtariVideoOutput
{
    AtariVideoConnection VideoConnection { get; set; }
}

/// <summary>Znacznik obrazu VIC-20 (klatka VIC-I z ramką).</summary>
public readonly struct Vic20Frame;

/// <summary>Znacznik obrazu Commodore 16 / Plus/4 (TED, ta sama klatka co VIC-20).</summary>
public readonly struct Plus4Frame;

/// <summary>Znacznik obrazu Commodore PET (40/80 kolumn, monitor zielony).</summary>
public readonly struct PetFrame;

/// <summary>Znacznik obrazu Amstrad CPC (Gate Array, klatka 768×272 z ramką).</summary>
public readonly struct CpcFrame;

/// <summary>Znacznik obrazu MSX1 (TMS9918A, klatka 280×240 z ramką).</summary>
public readonly struct MsxFrame;

/// <summary>Znacznik obrazu Atari 8-bit (ANTIC/GTIA, 320×192).</summary>
public readonly struct Atari800Frame;
