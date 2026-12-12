# Kartridże NES: zasady wspólne dla planów

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement these plans task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

## Cel i zakres

Część wspólna planów mapperów z tego katalogu: miejsce w kodzie, poziomy testów, ograniczenia i brakujące haki. Każdy plan mappera zakłada znajomość tego pliku.

## Stan

Wykonane 2026-12-12: płytki planów 01-15 są w kodzie. Wspólna część to klasa [BankedMapper](../../../../../src/Emulation/WpfApp4.Emu.Devices.Nes/Mappers/BankedMapper.cs) (sloty banków, PRG-RAM, stan zapisu), a haki z tabeli niżej są podłączone. Plany zostają jako opis zamierzonego zachowania; ich pola wyboru nie były odznaczane, testy jednostkowe zebrano w jednym pliku `BoardTests.cs`.

**Spec:** [projekt maszyny NES](../../specs/2026-12-11-nes-design.md), sekcja „Mappery i kartridże”.

## Ograniczenia globalne

- ROM-y nigdy nie trafiają do repozytorium. Lokalne obrazy: `roms/nes` (ignorowane przez git). Pobranie kolejnych z sieci wymaga zgody właściciela.
- Zachowanie jak na sprzęcie; żadnych poprawek pod tytuł gry ani sumę kontrolną.
- Gorące ścieżki (`CpuRead`, `CpuWrite`, `PpuRead`, `CpuClock`, `PpuAddressChanged`) bez alokacji. Pomiar `NesPerformanceBenchmarkTests` przed i po (Release, najlepszy z kilku przebiegów), liczby w komunikacie commita.
- Build: 0 ostrzeżeń, 0 błędów.
- Commit dopiero na prośbę właściciela; jeden mapper to jeden commit.

## Jak dodać mapper

| Krok | Plik |
|---|---|
| Klasa `internal sealed class XxxMapper : INesMapper` | `src/Emulation/WpfApp4.Emu.Devices.Nes/Mappers/Xxx.cs` |
| `case` z numerem i kontrolą rozmiarów (`Require`) | `src/Emulation/WpfApp4.Emu.Devices.Nes/NesMapperFactory.cs` |
| Lustro nametable | istniejąca klasa `NametableRam` (`SetMirroring`) |
| Stan zapisu | `CaptureState` / `RestoreState` z kontrolą długości, wzór: `Mappers/Cnrom.cs` |
| Bateria | `BatteryRam`, `BatteryDirty`, `ClearBatteryDirty` |

Kontrakt: [INesMapper.cs](../../../../../src/Emulation/WpfApp4.Emu.Devices.Nes/INesMapper.cs).

## Haki, których jeszcze brakuje

Dodaje je pierwszy plan, który ich potrzebuje.

| Hak | Dziś | Dodaje plan | Potrzebują też |
|---|---|---|---|
| `CpuClock()` raz na cykl CPU, także w cyklach DMA | zadeklarowany w interfejsie, nikt go nie woła | [01 MMC1](01-mmc1.md) | 02, 10, 11, 12, 13, 14 |
| `byte PpuPeek(ushort)` bez skutków ubocznych; używają go `CaptureNametables`, `CapturePatterns` i `BlarggRunner.ScreenText` | brak, podglądy wołają `PpuRead` | [07 MMC5](07-mmc5.md) | 08, 09 |
| `void PpuRegisterWrite(ushort, byte)` (podsłuch `$2000`/`$2001`) | brak | [07 MMC5](07-mmc5.md) | — |

`PpuAddressChanged` i `IrqLine` są już podłączone. PPU nie ogłasza adresu samego dostępu przez `$2007`, tylko adres po inkrementacji i po zapisie do `$2006`.

## Testy

1. **Jednostkowe na syntetycznym ROM-ie:** `tests/Emulation/WpfApp4.Emu.Devices.Nes.Tests/<Nazwa>MapperTests.cs`. Wzór pomocników `Prg`, `Chr`, `Cart`, `Read`: `MapperTests.cs`. To właściwy werdykt, gdy ROM testowy nie ma automatycznego wyniku.
2. **ROM-y z wynikiem automatycznym:** `tests/Emulation/WpfApp4.Emu.Machines.Nes.Tests/MapperRomTests.cs` (plik tworzy plan 01). Atrybut `[NesrefFact("nes-test-roms/<ścieżka>")]`; przedrostek `nes-test-roms/` jest pomijany, gdy `NESREF_DIR` wskazuje `roms/nes`.
   - protokół `$6000`: `BlarggRunner.AssertPasses(path, sekundy)`,
   - wynik w `$F8` (ROM-y blargg z 2005): `BlarggRunner.AssertTimingRomPasses(path)`.
3. **ROM-y bez werdyktu (obraz):** najpierw odbiór w uruchomionej aplikacji przez MCP (`emulator_media` → `cartridge_insert`, `emulator_control` → `screenshot`). Po akceptacji obraz utrwala test z sumą klatki, dodany do `MapperRomTests.cs`:

```csharp
private static string FrameHash(string path, int frames)
{
    var machine = NesMachine.Create(NesProfile.All[0], File.ReadAllBytes(NesRef.Resolve(path)));
    for (int i = 0; i < frames; i++) machine.StepFrame();
    return Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(machine.Bus.Ppu.Frame)));
}
```

Sumy nie zapisuje się przed obejrzeniem obrazu: inaczej test utrwali błąd.

Uruchomienie:

```powershell
$env:NESREF_DIR = (Resolve-Path roms/nes).Path
dotnet test tests/Emulation/WpfApp4.Emu.Devices.Nes.Tests --nologo -v minimal
dotnet test tests/Emulation/WpfApp4.Emu.Machines.Nes.Tests -c Release --nologo -v minimal
```

## Źródła brakujących ROM-ów testowych

Stan 2026-12-12. Pobrane za zgodą właściciela do `roms/nes`; `vrc24test`, testy N163 i testy submapperów VRC7 trzeba pobrać ręcznie w przeglądarce, bo forum nesdev odmawia automatycznego pobierania (403).

| ROM | Plany | Co sprawdza | W `roms/nes` | Źródło |
|---|---|---|---|---|
| Holy Mapperel (tepples, zlib) | 01-05, 08, 09, 11 | banki PRG i CHR, PRG-RAM, CHR-RAM, lustro, z grubsza IRQ | `holy-mapperel/testroms/` | [repozytorium](https://github.com/pinobatch/holy-mapperel), wydanie `v0.02` |
| nes-audio-tests (bbbradsmith, wolne użycie) | 07, 11-14 | dźwięk rozszerzeń; ocena odsłuchem lub porównaniem WAV | `nes-audio-tests/` | [repozytorium](https://github.com/bbbradsmith/nes-audio-tests), katalog `build/` |
| `vrc24test` (AWJ) | 06, 10 | wszystkie warianty VRC2 i VRC4 | **brak** | [wątek](http://forums.nesdev.org/viewtopic.php?f=3&t=16009) |
| `vrc6test` (natt) | 12 | lustro i banki CHR VRC6 | `vrc6test/` | [wątek](https://forums.nesdev.org/viewtopic.php?t=11028), plik z mediafire |
| `fme7acktest`, `fme7ramtest` (tepples) | 11 | potwierdzanie IRQ, rozmiar PRG-RAM | `fme7acktest/`, `fme7ramtest/` | [little-things-nes](https://github.com/pinobatch/little-things-nes), wydanie `v20.10` |
| `n163_soundram`, `n163_soundram_init` (rainwarrior) | 13 | odczyt i stan początkowy RAM dźwięku | **brak** | [post 1](https://forums.nesdev.org/viewtopic.php?p=284414#p284414), [post 2](https://forums.nesdev.org/viewtopic.php?p=285135#p285135), [wątek](https://forums.nesdev.org/viewtopic.php?t=24349) |
| ROM-y testowe submapperów VRC7 | 14 | wybór A3 / A4 (autora i zawartości nie sprawdziłem) | **brak** | [wątek](https://forums.nesdev.org/viewtopic.php?f=3&t=17573#p223145), link z [wiki VRC7](https://www.nesdev.org/wiki/VRC7) |
| `vrc7test` (zzo38) | 14 | ROM i źródło; zakresu nie sprawdziłem | **brak** | [vrc7test.zip](http://zzo38computer.org/nes_program/vrc7test.zip), serwer nie odpowiadał 2026-12-12 |

Holy Mapperel pokazuje na ekranie czterocyfrowy kod (WRAM, PRG, IRQ, CHR); `0000` oznacza brak zastrzeżeń. Archiwum `christopherpow/nes-test-roms` nie zawiera go, `vrc24test` ani testów FME-7. IRQ VRC7 nie sprawdza żaden z powyższych.

## Zamknięcie każdego planu

- [ ] Testy obu projektów przechodzą; każde nowe pominięcie ma w kodzie opisaną przyczynę.
- [ ] Zrzut z aplikacji przez MCP dla co najmniej jednego ROM-u tego mappera.
- [ ] Jeśli Holy Mapperel obejmuje ten mapper: kod `0000`.
- [ ] Aktualizacja [opisu NES](../../nes.md), [roadmapy](../../../machines-roadmap.md), checklisty (`pwsh -File scripts/emulation-checklist.ps1 validate`) i tabeli w [indeksie](../../README.md).
- [ ] `pwsh -NoProfile -File scripts/validate-docs.ps1`.
