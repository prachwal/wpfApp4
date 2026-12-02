using System.Collections.Immutable;
using WpfApp4.Terminal.Screen;

namespace WpfApp4.Terminal.SetUp;

public sealed record TerminalSettings
{
    public int Columns { get; init; } = 80;
    public ImmutableArray<bool> TabStops { get; init; } = CreateFactoryTabStops();
    public bool SmoothScroll { get; init; }
    public bool AutoRepeat { get; init; } = true;
    public bool ReverseScreen { get; init; }
    public CursorStyle CursorStyle { get; init; } = CursorStyle.Block;
    public bool MarginBell { get; init; }
    public bool KeyClick { get; init; } = true;
    public bool AnsiMode { get; init; } = true;
    public bool AutoXonXoff { get; init; } = true;
    public bool UseUkCharset { get; init; }
    public bool Wrap { get; init; }
    public bool NewLine { get; init; }
    public bool Interlace { get; init; }
    public bool ParitySenseEven { get; init; }
    public bool ParityEnabled { get; init; }
    // Bity danych (7/8); SerialLine liczy bity całej ramki (10/11), więc T12 nie przypisuje tego pola wprost.
    public int BitsPerCharacter { get; init; } = 8;
    public int PowerHz { get; init; } = 60;
    public double TransmitBaud { get; init; } = 9600;
    public double ReceiveBaud { get; init; } = 9600;
    public string AnswerbackMessage { get; init; } = string.Empty;
    public bool Online { get; init; } = true;
    public int Brightness { get; init; } = 15;

    public static TerminalSettings FactoryDefaults => new();

    private static ImmutableArray<bool> CreateFactoryTabStops()
    {
        var stops = ImmutableArray.CreateBuilder<bool>(ScreenSnapshot.MaxColumns);
        for (var column = 0; column < ScreenSnapshot.MaxColumns; column++)
        {
            stops.Add(column >= 8 && (column - 8) % 8 == 0);
        }

        return stops.MoveToImmutable();
    }
}
