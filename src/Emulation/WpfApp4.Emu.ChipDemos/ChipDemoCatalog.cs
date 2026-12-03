using WpfApp4.Emu.ChipDemos.Demos;
using WpfApp4.Emu.ChipDemos.Tools;

namespace WpfApp4.Emu.ChipDemos;

/// <summary>Jedyne źródło listy dem. Etap 1 (T13.04): timery i porty PC oraz wspólne 65xx; testery rejestrów tylko dla tych układów.</summary>
public static class ChipDemoCatalog
{
    public static IReadOnlyList<Func<ChipDemo>> Factories { get; } =
    [
        static () => new Pit8253ModesDemo(), static () => new PcSpeakerDemo(), static () => new Ppi8255PortsDemo(),
        static () => new Via6522TimersDemo(), static () => new Pia6820ControlLinesDemo(),
        .. ChipCatalog.All.Select(static entry => (Func<ChipDemo>)(() => new RegisterTesterDemo(entry))),
    ];

    public static IReadOnlyList<ChipDemo> CreateAll() => Factories.Select(static factory => factory()).ToArray();
}
