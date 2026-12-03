using WpfApp4.Emu.Cpu.I80286;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

/// <summary>
/// Prawdziwy BIOS IBM AT 5170 (64 KiB) z lokalnego roms/ibm-pc-at-5170; bez pliku testy się pomijają.
/// Stan na 2026-12-03: BIOS nie staje. Test pamięci (2 MiB, 64 KiB bloki, wzorce AA55/FFFF) biegnie w trybie chronionym:
/// CS=0040h to selektor GDT o bazie F0000h, więc CS:IP 0040:1Axx to zwykły kod BIOS-u, a POST 31h/32h to kolejne bloki pamięci.
/// Pełny test kończy się ok. 120 M taktów; po ok. 150 M BIOS czeka na F1 (komunikaty 162/401), po F1 wchodzi w ROM BASIC (ok. 192 M taktów).
/// </summary>
public sealed class PcAtRealBiosTests
{
    private const string BiosFile = "ibm-pc-at-5170-bios.rom";
    private const long BootCycles = 80_000_000; // ok. 13 s czasu 6 MHz; start i licznik pamięci mieszczą się w tym limicie
    private const long MemoryCountedCycles = 150_000_000; // po teście pamięci i komunikatach, przed F1
    private const long BasicCycles = 230_000_000; // ROM BASIC po F1 (ok. 192 M taktów) z zapasem
    private const byte ScanCodeF1 = 0x05; // set 2: F1

    [LocalAtRomFact(BiosFile)]
    public void RealAtBios_ShouldStartPostAndShowMemoryCount()
    {
        var (_, bus, _) = Boot(exactTiming: false, BootCycles);

        Assert.True(bus.Post.WriteCount > 0, "BIOS nie wypisał żadnego kodu POST na port 80h.");
        Assert.Contains("KB OK", ScreenText(bus), StringComparison.Ordinal);
    }

    [LocalAtRomFact(BiosFile)]
    public void RealAtBios_ShouldNotStallAfterMemoryCount()
    {
        var (built, bus, cpu) = Boot(exactTiming: false, MemoryCountedCycles);

        // Test pamięci skończony: POST nie kręci się w 31h/32h, a BIOS czeka na F1 po komunikacie o ustawieniach/ekranie.
        Assert.False(bus.Post.LastCode is 0x31 or 0x32,
            $"Test pamięci się zapętlił: CS:IP={cpu.CodeSegment:X4}:{cpu.InstructionPointer:X4}, ostatni kod POST={bus.Post.LastCode:X2}, ekran: {ScreenText(bus).Trim()}");
        Assert.Contains("RESUME", ScreenText(bus), StringComparison.Ordinal);

        // Po F1 BIOS wchodzi w ROM BASIC (brak dyskietki startowej).
        Assert.True(bus.KeyboardController.TrySendKeyTap(ScanCodeF1), "Klawiatura nie przyjęła F1.");
        Run(built, BasicCycles - MemoryCountedCycles);
        Assert.Contains("Personal Computer Basic", ScreenText(bus), StringComparison.Ordinal);
    }

    /// <summary>Z kartą EGA i jej option ROM-em (roms/ibm-ega): POST bez 162/401/1780 i ROM BASIC bez F1.</summary>
    [LocalEgaRomFact]
    public void RealAtBios_WithEgaOptionRom_ShouldBootToRomBasicWithoutSetupErrors()
    {
        var ega = File.ReadAllBytes(LocalEgaRomFactAttribute.Path!);
        var (_, bus, _) = Boot(exactTiming: false, BasicCycles, ega);

        var screen = ScreenText(bus);
        Assert.Contains("Personal Computer Basic", screen, StringComparison.Ordinal);
        Assert.DoesNotContain("401", screen, StringComparison.Ordinal);
        Assert.DoesNotContain("162", screen, StringComparison.Ordinal);
        Assert.DoesNotContain("1780", screen, StringComparison.Ordinal);
    }

    private static (BuiltMachine Built, AtBus Bus, Cpu80286 Cpu) Boot(bool exactTiming, long cycles, byte[]? egaRom = null)
    {
        var path = LocalAtRoms.Find(BiosFile) ?? throw new InvalidOperationException("Brak lokalnego BIOS-u AT.");
        var profile = new MachineProfile(PcAtMachine.ProfileName, "80286", PcAtMachine.ClockHz, [], [], []);
        var built = PcAtMachine.Create(profile, File.ReadAllBytes(path), hardware: new PcAtHardware(ExactTiming: exactTiming, CmosDirectory: AtTestSupport.TempCmosDirectory()),
            egaBios: egaRom is null ? null : (ReadOnlyMemory<byte>?)egaRom);
        var bus = Assert.IsType<AtBus>(built.Machine.Bus);
        var cpu = Assert.IsType<Cpu80286>(built.Machine.Cpu);
        built.Machine.Reset();
        Run(built, cycles);
        return (built, bus, cpu);
    }

    private static void Run(BuiltMachine built, long cycles)
    {
        for (long done = 0; done < cycles; done += 200_000) built.Machine.Run(200_000, CancellationToken.None);
    }

    private static string ScreenText(AtBus bus)
    {
        var cells = new byte[EgaAdapter.Columns * EgaAdapter.Rows];
        var attributes = new ushort[cells.Length];
        bus.Ega!.CopyFrameTo(cells, attributes);
        var text = new char[cells.Length + EgaAdapter.Rows];
        var index = 0;
        for (var row = 0; row < EgaAdapter.Rows; row++)
        {
            for (var column = 0; column < EgaAdapter.Columns; column++)
            {
                var value = cells[row * EgaAdapter.Columns + column];
                text[index++] = value is >= 0x20 and < 0x7F ? (char)value : ' ';
            }
            text[index++] = '\n';
        }
        return new string(text);
    }
}
