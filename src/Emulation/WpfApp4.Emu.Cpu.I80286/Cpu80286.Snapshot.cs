using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Snapshots;

namespace WpfApp4.Emu.Cpu.I80286;

// Migawka maszyny AT: sekcja "cpu" (rejestry i stan rdzenia z Capture/Restore) oraz sekcje magistrali (RAM).
// Stan urządzeń (PIC, PIT, DMA, FDC, CMOS, karta wideo) nie jest jeszcze zapisywany.
public sealed partial class Cpu80286
{
    /// <summary>Klucz maszyny z magistrali (profil); bez magistrali używa nazwy rdzenia.</summary>
    public string MachineKey => (_bus as IMachineSnapshot)?.MachineKey ?? Name;

    public IReadOnlyDictionary<string, byte[]> CaptureSections()
    {
        var sections = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["cpu"] = Capture().State };
        if (_bus is IMachineSnapshot bus)
            foreach (var (key, value) in bus.CaptureSections()) sections[key] = value;
        return sections;
    }

    public void RestoreSections(IReadOnlyDictionary<string, byte[]> sections)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if (!sections.TryGetValue("cpu", out var state)) throw new InvalidDataException("Migawka nie zawiera sekcji procesora.");
        Restore(new CpuSnapshot(Name, 1, state));
        if (_bus is IMachineSnapshot bus) bus.RestoreSections(sections);
    }
}
