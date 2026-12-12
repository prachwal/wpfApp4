# NES, etap 1 (rdzeń): plan wdrożenia

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Cel:** Działający NES (NTSC i PAL) dokładny co do kropki PPU i cyklu CPU: CPU 2A03, PPU 2C02/2C07, APU z DMC i OAM DMA, magistrala z open bus, kartridże iNES/NES 2.0 z mapperami NROM, UxROM, CNROM, AxROM, pad standardowy, moduł WPF, sterowanie przez MCP, zapis stanu i dokumentacja.

**Architektura:** `Cpu6502` (wariant `Ricoh2A03`) wykonuje jeden cykl magistrali na dostęp. `NesBus.Read/Write` przesuwa zegar nadrzędny, uruchamia PPU i APU (`RunTo`) do chwili dostępu, wykonuje dostęp i dosuwa resztę cyklu (podejście A z projektu; zamiana na B to zmiana planisty, nie układów).

**Stos:** C# 14 / .NET 10, xUnit, CommunityToolkit.Mvvm, istniejące kontrakty `WpfApp4.Emu.Abstractions`, `WpfApp4.Emu.Runtime`, `IRasterMachineSession`.

**Spec:** [2026-12-11-nes-design.md](../specs/2026-12-11-nes-design.md). Zakres: tylko etap 1. Etapy 2–4 dostają osobne plany.

## Stan

Plan w toku. Aktualizacja 2026-12-12. Zakres bieżącego kodu i nieukończone próby ROM opisuje [dokumentacja NES](../nes.md).

### Potwierdzone wyniki

| Sprawdzenie | Wynik |
|---|---|
| Kompilacja całego rozwiązania WpfApp4 | `dotnet build WpfApp4.slnx`: 0 ostrzeżeń, 0 błędów (2026-12-12). |
| Testy układów NES i modułu | 224/224 testów urządzeń oraz 9/9 testów modułu zaliczonych. |
| AccuracyCoin | Release: ROM zakończył 147/147 testów po 62 s emulowanych; po odwzorowaniu fazy wyjścia kontrolera i poprawce PPU: 122 zaliczone, 25 niezaliczonych, 0 nierozstrzygniętych. Test `Scanline0Sprites` przechodzi jako wariant 2: PPU zachowuje wtórny OAM, gdy wygaszenie obejmuje okres czyszczenia na linii przygotowawczej, i pobiera go dla linii 0; nie jest to pełny model przesuwników sprite’ów. Test `ControllerStrobing` przechodzi; dodatkowe próbkowanie IRQ/NMI przy RDY nie zmieniło wyniku. Pozostałe grupy rozbieżności opisano w `nes.md`. |
| Testy maszyny NES | Pełny projekt z `NESREF_DIR=roms/nes`: 186 zaliczone, 15 pominiętych, 0 niezaliczonych. Profile 1/1, magistrala 13/13, DMA 15/15 oraz zgodność `nestest` z logiem na 8991 instrukcjach. Pominięcie `sprite_ram.nes` („brak OAM DMA”) jest nieaktualne: 2026-12-12 ROM uruchomiony poza testami dał wynik `$01` (zdany). |
| Zrzuty PPU przez MCP | Test hosta 2/2; runtime potwierdził długości: paleta 32 B, OAM 256 B, nametables 4096 B, pattern tables 8192 B. |
| Integracja hosta | Cały projekt `WpfApp4.Tests`: 251/251, w tym `EmulationChecklistTests` (2026-12-12). |
| Regresje wspólnego CPU i C64 | MOS 6502 218/218. C64 452 zaliczone testy, 7 pominiętych i 0 niezaliczonych. |
| Działająca aplikacja | Bieżący proces MCP widzi otwarty widok NES, działającą maszynę NTSC i wsunięty `nestest.nes`. Menu ROM-u pokazuje `OK` przy „Run all tests” i widocznych kategoriach. `nes_set_buttons` z `Down` przytrzymanym przez 1,5 s przesunęło zaznaczenie z „Run all tests” do „Immediate tests” (menu powtarza wejście); `[]` zwolniło przyciski; klawisz strzałki również działa po ustawieniu fokusu na `MachineScreenBorder`. |
| Checklista możliwości | `emulation-checklist.ps1 validate` potwierdził 24 maszyny po 20 możliwości. |

Pełny `dotnet test WpfApp4.slnx --no-build` (Debug, `NESREF_DIR=roms/nes`, 2026-12-12) zakończył się kodem 1. Niezaliczonych jest 11 testów poza modułami NES: `Emu.Machines.Pc.Mapping.Tests` 7 z 123, `Modules.Pc.Tests` 2 z 204, `Modules.AppleLisa.Tests` 1 z 1 i `Emu.Machines.X68000.Tests` 1 z 29 (`TvramRenderBestOfFiveAllocatesZeroBytes`). Nie sprawdzono, czy te błędy występują też bez zmian tego etapu. `scripts/validate-docs.ps1` przechodzi; `emulation-checklist.ps1 validate` przechodzi dla 24 maszyn. ROM w oknie pokazuje `OK` dla „Run all tests” i widocznych kategorii, a `nes_set_buttons` przesunęło znacznik menu. Windows nie zgłaszał fizycznego kontrolera XInput; ręczny odbiór dźwięku pozostaje niepotwierdzony. Kroki sprawdzające stan sprzed implementacji zostają otwarte, bo nie ma wiarygodnego wyniku sprzed zmian.

## Ograniczenia globalne

Dotyczą każdego zadania.

- Zależności tylko w dół: app → moduły → `WpfApp4.Abstractions` → `src/Emulation` (bez WPF w Emulation).
- Gorące pętle (PPU `RunTo`, APU, `NesBus.Read/Write`, rdzeń CPU) bez alokacji: bez LINQ, domknięć, boksowania, `string`/`List`, zdarzeń i logowania na kropkę lub cykl. Zmiana w gorącej ścieżce ma pomiar przed i po tą samą metodą; marker `// perf-reviewed YYYY-MM-DD: <co zrobiono; zmierzone X -> Y>`; skrót ze znanym sufitem to `// perf-todo: <sufit i droga ulepszenia>`.
- Zmiana rdzenia `Cpu6502` nie może zmienić wyników testów C64, 6502 i Lorenza (`tests/Emulation/WpfApp4.Emu.Cpu.Mos6502.Tests`, `...Machines.C64.Tests`).
- Wszystkie napisy dla użytkownika w `src/WpfApp4/Resources/Strings.resx` (en-US) i `Strings.pl.resx` (pl-PL), nigdy w XAML/ViewModelu. `Zero Code-Behind`: `.xaml.cs` tylko `InitializeComponent()`.
- Wersje pakietów tylko w `Directory.Packages.props`. Logowanie przez `[LoggerMessage]`.
- Kontrolery zachowują się jak oryginał (dekodowanie, bity, poziomy aktywne); każdy kruczek ma test, źródło w komentarzu.
- ROM-y, obrazy i programy testowe nigdy w repo ani w `git add`. Programy testowe leżą w `C:\Users\przem\source\_nesref` (pobrane za zgodą użytkownika 2026-12-11: `nes-test-roms`, `AccuracyCoin`, `nestest.nes` i `nestest.log`). Testy zależne od nich pomijają się, gdy katalogu brak; ścieżka z zmiennej środowiskowej `NESREF_DIR`, domyślnie powyższa.
- Nie commituj ani nie pushuj, dopóki użytkownik o to nie poprosi. Kroki „Punkt kontrolny" kończą się zielonym buildem i testami. Gdy użytkownik poprosi o commit, komunikat kończy się linią `Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>`.
- Weryfikacja: `dotnet build WpfApp4.slnx --nologo -v minimal` (0 ostrzeżeń, 0 błędów), `dotnet test <projekt> --no-build --nologo -v minimal`. Pełny `dotnet test WpfApp4.slnx` trwa ok. 7 minut i to nie zawieszenie; uruchamiaj tylko na końcu zadania 17.
- Persona i żargon tylko w czacie; kod, komunikaty i dokumenty bez nich. Dokumentacja po polsku wg [standardu](../../../documentation-standard.md).
- Profile etapu 1: `nes-ntsc`, `nes-pal`. `famicom-ntsc` i `dendy` należą do etapu 3.

## Fokus przeglądu

Klasy wejść i awarii, które projekt sugeruje, a żadne zadanie ich nie ćwiczy z urzędu; każda ma test przypięty do zadania w nawiasie.

1. Nagłówek z śmieciami w bajtach 12–15 (np. `DiskDude!`), ucięty plik PRG/CHR, trainer 512 B: czysty błąd lub poprawne wczytanie, nigdy wyjątek spoza `InvalidDataException`. (zad. 2)
2. Nieobsługiwany mapper: czytelny błąd z numerem, poprzednia maszyna zostaje, `LastError` ustawiony. (zad. 2, 15)
3. Odczyt `$6000-$7FFF` bez PRG-RAM i `$4020-$5FFF` na NROM: wartość open bus, nie 0. (zad. 3)
4. Zapis stanu w środku klatki i w środku DMA, przywrócenie: dalszy przebieg identyczny co do bitu (haszowanie ramek i próbek). (zad. 14)
5. Reset kontra włączenie zasilania: reset nie czyści RAM ani `OAM`, a PPU ignoruje rejestry w okresie rozgrzewki po obu; PAL i NTSC mają inne czasy klatki i inną częstość próbek dźwięku. (zad. 5, 13)

---

## Mapa plików

| Projekt (nowy) | Odpowiedzialność |
|---|---|
| `src/Emulation/WpfApp4.Emu.Devices.Nes` | `NesRegionTiming`, `IMasterClocked`, `Ppu2C02`, `NesPalette`, `Apu2A03` i kanały, `NesMixer`, `NesAudioResampler`, `INesMapper` i mappery, `NesCartridge`, `NesMapperFactory`, `NesPad` |
| `src/Emulation/WpfApp4.Emu.Machines.Nes` | `NesProfile`, `NesBus`, `NesDma`, `NesMachine`, `NesMachineSnapshot` |
| `src/Modules/WpfApp4.Modules.Nes` | `NesModule`, `NesEmulatorSession`, `NesViewModel`, `Resources/NesTemplates.xaml` |
| `tests/Emulation/WpfApp4.Emu.Devices.Nes.Tests` | testy układów |
| `tests/Emulation/WpfApp4.Emu.Machines.Nes.Tests` | testy maszyny i zestawy ROM |
| `tests/Modules/WpfApp4.Modules.Nes.Tests` | testy sesji i ViewModelu |

Zmieniane istniejące pliki: `WpfApp4.slnx`, `src/WpfApp4/WpfApp4.csproj` (kopiowanie zależności modułu, wzór: `_MegaDriveDeps`), `src/WpfApp4/appsettings.json` (`App:Modules`), `src/WpfApp4/Resources/Strings*.resx`, `tests/WpfApp4.Tests/ModuleLoaderTests.cs`, `src/Emulation/WpfApp4.Emu.Cpu.Mos6502/Cpu6502.cs`, `src/WpfApp4.Abstractions/Services/EmulatorExtensionContracts.cs`, `docs/emulation/*`. Wzorce do naśladowania: projekty i moduł Mega Drive ([megadrive.md](../../megadrive.md)).

---

### Zadanie 1: Szkielet projektów, zegar i profile

**Pliki:**
- Utwórz: trzy projekty `src` i trzy projekty `tests` z tabeli, w stylu `WpfApp4.Emu.Machines.MegaDrive.csproj` (net10.0, tylko `ProjectReference`); moduł `net10.0-windows` z `UseWPF`, `CommunityToolkit.Mvvm`, `Microsoft.Extensions.Hosting` jak w `WpfApp4.Modules.MegaDrive.csproj`
- Utwórz: `Devices.Nes/NesRegionTiming.cs`, `Devices.Nes/IMasterClocked.cs`, `Machines.Nes/NesProfile.cs`
- Zmień: `WpfApp4.slnx`
- Test: `tests/Emulation/WpfApp4.Emu.Devices.Nes.Tests/NesRegionTimingTests.cs`

**Interfejsy:**
- Produkuje: `public sealed record NesRegionTiming(long MasterClockHz, int CpuDivisor, int PpuDivisor, int Scanlines, int PreRenderLine, int VblankLine, bool OddFrameDotSkip, int WarmupCpuCycles, int ReadPhase, int WritePhase)` ze statykami `Ntsc` i `Pal`; właściwości `CpuClockHz`, `DotsPerFrame` (341 × `Scanlines`), `MasterClocksPerFrame`.
- Produkuje: `public interface IMasterClocked { void RunTo(long masterClock); }`.
- Produkuje: `public sealed record NesProfile(string Id, string DisplayNameKey, NesRegionTiming Timing)` ze statyczną `All` = `nes-ntsc`, `nes-pal`; `FramesPerSecond`.
- `ReadPhase` i `WritePhase` to liczby zegarów nadrzędnych od początku cyklu CPU do dostępu. Wartości początkowe NTSC: odczyt 5, zapis 7 (dostęp odczytu wcześniej niż zapisu; wg nesdev i Mesena). Wartości docelowe ustalają testy z zadań 5 i 6; PAL zaczyna od tych samych proporcji.

- [x] **Krok 1: Napisz testy** `NesRegionTimingTests`: `Ntsc_CpuClock_Is_MasterOver12` (`MasterClockHz` 21 477 272, `CpuClockHz` 1 789 773); `Ntsc_Has_262_Scanlines_Prerender_261_Vblank_241`; `Pal_Has_312_Scanlines_Prerender_311_Vblank_241_NoOddSkip` (`MasterClockHz` 26 601 712, `CpuDivisor` 16, `PpuDivisor` 5); `Ntsc_Master_Clocks_Per_Frame_Is_357368` (262 × 341 × 4); `Warmup_Ntsc_29658_Pal_33132`; `Profiles_All_Contains_nes_ntsc_And_nes_pal`.
- [ ] **Krok 2: Uruchom** `dotnet test tests/Emulation/WpfApp4.Emu.Devices.Nes.Tests --nologo -v minimal`; oczekiwane: nie kompiluje się lub czerwone.
- [x] **Krok 3: Zaimplementuj** typy powyżej (rekordy z wartościami z testów) i dodaj projekty do `WpfApp4.slnx`.
- [x] **Krok 4: Uruchom testy**; projekt urządzeń 224/224, build całego rozwiązania 0/0.
- [x] **Krok 5: Punkt kontrolny** (zielone testy).

### Zadanie 2: Kartridż (iNES, NES 2.0) i interfejs mappera

**Pliki:**
- Utwórz: `Devices.Nes/NesCartridge.cs`, `Devices.Nes/INesMapper.cs`, `Devices.Nes/NesMapperFactory.cs`
- Test: `Devices.Nes.Tests/NesCartridgeTests.cs`

**Interfejsy:**
- Produkuje: `public enum NesMirroring { Horizontal, Vertical, FourScreen, SingleScreenLow, SingleScreenHigh }`.
- Produkuje: `public sealed record NesCartridge(int Mapper, int Submapper, byte[] PrgRom, byte[] ChrRom, int PrgRamSize, int PrgNvramSize, int ChrRamSize, int ChrNvramSize, NesMirroring Mirroring, bool HasBattery, bool IsNes20, int ConsoleType, int TimingMode)` ze statyczną `Parse(ReadOnlySpan<byte> file)` rzucającą `InvalidDataException`.
- Produkuje: `public interface INesMapper`:
  - `bool CpuRead(ushort address, out byte value)` (false = brak sterowania magistralą, czyli open bus),
  - `void CpuWrite(ushort address, byte value)`,
  - `byte PpuRead(ushort address)` i `void PpuWrite(ushort address, byte value)` (`$0000-$3EFF`: CHR i nametable),
  - `void PpuAddressChanged(ushort address) {}` (domyślnie nic; dla A12 w etapie 2),
  - `bool NeedsCpuClock => false` i `void CpuClock() {}`,
  - `bool IrqLine => false`,
  - `float ExpansionAudio() => 0f`,
  - `byte[]? BatteryRam { get; }`,
  - `byte[] CaptureState()` i `void RestoreState(byte[] state)`.
- Produkuje: `public static class NesMapperFactory { public static INesMapper Create(NesCartridge cartridge); }` rzucające `NotSupportedException` z numerem mappera; w tym zadaniu tylko mapper 0 (NROM: PRG 16/32 KiB, 16 KiB odbijane w `$C000`, PRG-RAM `$6000-$7FFF` o rozmiarze z nagłówka, CHR-ROM lub CHR-RAM 8 KiB, mirroring z nagłówka).

- [x] **Krok 1: Napisz testy** `NesCartridgeTests`: `Parse_Ines_16K_Prg_8K_Chr_Vertical` (mapper 0, `PrgRom.Length` 16384); `Parse_Nes20_Reads_Submapper_And_Ram_Sizes` (bajt 7 bity 2–3 równe 2; submapper w bajcie 8 bity 4–7; PRG-RAM z bajtu 10 jako `64 << n`); `Parse_Trainer_Is_Skipped_512_Bytes`; `Parse_DiskDude_Junk_In_Bytes_12_15_Is_Ignored_For_Ines1`; `Parse_Truncated_Prg_Throws_InvalidDataException`; `Parse_Bad_Magic_Throws_InvalidDataException`; `Nrom_16K_Mirrors_At_C000`; `Nrom_Without_PrgRam_Read_6000_Returns_False` (open bus; fokus 3); `Nrom_ChrRam_Writable_When_No_ChrRom`; `Factory_Unknown_Mapper_Throws_NotSupportedException_With_Number` (fokus 2).
- [ ] **Krok 2: Uruchom**; oczekiwane: czerwone.
- [x] **Krok 3: Zaimplementuj** `Parse` (iNES 1: bajty 4–9; NES 2.0: rozszerzone rozmiary, notacja wykładnicza dla dużych rozmiarów ROM; pole `TimingMode` 0 = NTSC, 1 = PAL) i NROM wg wzoru wyżej.
- [x] **Krok 4: Uruchom testy**; oczekiwane: zielone.
- [x] **Krok 5: Punkt kontrolny.** Testy urządzeń i pełny build przechodzą.

### Zadanie 3: Magistrala CPU, open bus i `nestest`

**Pliki:**
- Utwórz: `Machines.Nes/NesBus.cs`, `Machines.Nes/NesMachine.cs` (wersja z CPU i magistralą; PPU/APU jako atrapy), `Devices.Nes/Ppu2C02.cs` (tylko atrapa rejestrów zwracająca zatrzask), `Devices.Nes/Apu2A03.cs` (atrapa)
- Zmień: `src/Emulation/WpfApp4.Emu.Cpu.Mos6502/Cpu6502.cs`: dodać `public bool NmiLine { get => _engine.NmiLevel; set => _engine.NmiLevel = value; }` (rdzeń już ma `NmiLevel` i wykrywanie zbocza; dziś publiczne jest tylko `RaiseNmi`)
- Test: `Machines.Nes.Tests/NesBusTests.cs`, `Machines.Nes.Tests/NestestTests.cs`, uzupełnienie `tests/Emulation/WpfApp4.Emu.Cpu.Mos6502.Tests`

**Interfejsy:**
- Konsumuje: `NesCartridge`, `INesMapper`, `NesProfile`, `Cpu6502` z `Cpu6502Variant.Ricoh2A03`.
- Produkuje: `public sealed class NesBus : IBus` z konstruktorem `NesBus(NesProfile profile, INesMapper mapper)`, polami `public long MasterClock`, `public byte OpenBus`, `public byte[] Ram` (2048), `public Ppu2C02 Ppu`, `public Apu2A03 Apu`, `public Cpu6502? Cpu { get; set; }`. `Read(uint)` i `Write(uint,byte)`: (1) `RunDevices(MasterClock + ReadPhase lub WritePhase)`, (2) dostęp, (3) `MasterClock` dosunięty do końca cyklu (`CpuDivisor`) i `RunDevices`. Mapa: `$0000-$1FFF` RAM z lustrami, `$2000-$3FFF` PPU (lustro co 8), `$4000-$4017` APU/I-O, `$4018-$401F` wyłączone, `$4020-$FFFF` mapper; brak sterowania = `OpenBus`; każdy odczyt ustawia `OpenBus`, z wyjątkiem odczytu `$4015` (nie zmienia zatrzasku zewnętrznego).
- Produkuje: `NesMachine.Create(NesProfile profile, byte[]? cartridgeFile)`; właściwości `Cpu`, `Bus`.

- [x] **Krok 1: Napisz testy** `NesBusTests`: `Ram_Mirrors_Every_0800` (zapis `$0000`, odczyt `$0800/$1000/$1800`); `Read_Unmapped_4020_Returns_Last_Bus_Value`; `Read_4015_Does_Not_Update_OpenBus`; `Cpu_Cycle_Costs_12_Master_Clocks_Ntsc_And_16_Pal` (policz `MasterClock` po jednym `Cpu.Step()` instrukcji NOP, 2 cykle); `Read_Phase_Is_Earlier_Than_Write_Phase`. `NestestTests.Nestest_Automation_Matches_Log`: wczytaj `nestest.nes`, ustaw PC `$C000` i `S=$FD`, `P=$24`, zapamiętaj cykle `CYC:7` na starcie; dla każdej linii `nestest.log` (do 8991) porównaj PC, A, X, Y, P, SP i licznik cykli CPU; na końcu bajty `$0002` i `$0003` są 0. (Stanu PPU z logu, kolumny `PPU:`, tu nie porównuj; to zadanie 5.)
- [ ] **Krok 2: Uruchom**; oczekiwane: czerwone.
- [x] **Krok 3: Zaimplementuj** `NesBus` i atrapy wg interfejsów. Test CPU: dodaj do `Cpu6502Tests` przypadek `NmiLine_Rising_Edge_Latches_Nmi`.
- [x] **Krok 4: Uruchom** testy NES i `tests/Emulation/WpfApp4.Emu.Cpu.Mos6502.Tests`; projekt maszyny NES 186 zaliczonych/15 pominiętych/0 błędów, MOS 6502 218/218.
- [x] **Krok 5: Sprawdź `Rdy`:** test `Rdy_Low_Halts_On_Read_But_Not_On_Write_Cycles` w `Cpu6502Tests` (zapisy trwają, odczyty czekają) i opisz wynik w nagłówku testu. Punkt kontrolny.

### Zadanie 4: Pad standardowy

**Pliki:**
- Utwórz: `Devices.Nes/NesPad.cs`
- Zmień: `NesBus.cs` (rejestry `$4016/$4017`)
- Test: `Devices.Nes.Tests/NesPadTests.cs`, `Machines.Nes.Tests/NesBusTests.cs`

**Interfejsy:**
- Produkuje: `public sealed class NesPad { public byte Buttons { get; set; } /* bit0 A, B, Select, Start, Up, Down, Left, Right */ public void Strobe(bool level); public bool ReadBit(); public byte[] CaptureState(); public void RestoreState(byte[] s); }`.
- Zachowanie: zapis `$4016` bit 0 = 1 trzyma rejestr w stanie „przeładuj"; odczyt przy strobe=1 zwraca stale A; po opadnięciu strobe kolejne odczyty zwracają A, B, Select, Start, Up, Down, Left, Right, a potem 1. Odczyt `$4016/$4017` zwraca bit 0 = dane, bity 1–4 = 0, bity 5–7 z zatrzasku magistrali (typowo `$40/$41`).

- [x] **Krok 1: Napisz testy** `NesPadTests`: `Reads_Eight_Buttons_In_Order_A_B_Select_Start_Up_Down_Left_Right`; `After_Eight_Reads_Returns_One`; `While_Strobe_High_Returns_A_Repeatedly`; `Reload_On_Strobe_Falling_Edge`. W `NesBusTests`: `Read_4016_Upper_Bits_Come_From_Open_Bus_0x40` (fokus: `lda $4016` daje `$40` lub `$41`).
- [ ] **Krok 2: Uruchom testy przed implementacją.**
- [x] **Krok 3: Implementacja.** Zaimplementuj standardowy pad i strobe obu portów na magistrali.
- [x] **Krok 4: Uruchom testy.** Testy układów NES i magistrali przeszły.
- [x] **Krok 5: Punkt kontrolny.** Testy wejścia urządzeń i sesji modułu przechodzą.

### Zadanie 5: PPU: czas, VBlank, NMI, rejestry

**Pliki:**
- Utwórz: `Devices.Nes/Ppu2C02.cs` (zastępuje atrapę)
- Zmień: `NesBus.cs` (rejestry PPU, `Cpu.NmiLine = Ppu.NmiLine` po każdym `RunTo`)
- Test: `Devices.Nes.Tests/Ppu2C02TimingTests.cs`, `Machines.Nes.Tests/PpuVblNmiRomTests.cs`

**Interfejsy:**
- Produkuje: `public sealed class Ppu2C02 : IMasterClocked` z konstruktorem `Ppu2C02(NesRegionTiming timing, INesMapper mapper)`, właściwościami `int Scanline`, `int Dot`, `long FrameCount`, `bool NmiLine`, `bool OddFrame`, `bool RenderingEnabled`; `byte ReadRegister(int register)` i `void WriteRegister(int register, byte value)` dla `register` 0–7; `void RunTo(long masterClock)` przesuwa PPU kropka po kropce (jedna kropka = `PpuDivisor` zegarów nadrzędnych); `void Reset()` (reset przyciskiem) i `void PowerOn(int phase)`.
- Zachowanie wg nesdev („PPU frame timing", „PPU registers", „NMI"): flaga VBlank ustawiana w (scanline 241, dot 1), kasowana w (pre-render, dot 1); `$2002` czyta flagi i kasuje VBlank oraz toggle `w`; odczyt `$2002` dokładnie w kropce ustawienia zwraca flagę nieustawioną i wygasza jej ustawienie i NMI; w kropce następnej zwraca ustawioną, ale wygasza NMI; NMI zgłaszane, gdy `VBlank && NmiEnable`, z wykrywaniem zbocza po stronie CPU; zapis `$2000` bit 7 przy ustawionej fladze VBlank daje zbocze NMI; pominięcie kropki (340,261) w klatce nieparzystej NTSC przy włączonym renderowaniu; rozgrzewka: `$2000`, `$2001`, `$2005`, `$2006` ignorowane przez `WarmupCpuCycles` cykli CPU po `PowerOn` (po `Reset` także); zatrzask danych PPU (open bus) z zanikaniem około sekundy; bity 0–4 `$2002` z zatrzasku.

- [x] **Krok 1: Napisz testy** `Ppu2C02TimingTests` (Ntsc, `RunTo` o N·4 zegarów): `Vblank_Set_At_Scanline_241_Dot_1`; `Vblank_Cleared_At_Prerender_Dot_1`; `Frame_Has_89342_Dots_When_Rendering_Disabled` i `Odd_Frame_Has_89341_Dots_When_Rendering_Enabled`; `Pal_Frame_Has_106392_Dots_And_No_Odd_Skip`; `Read_2002_On_Set_Dot_Returns_Clear_And_Suppresses_Nmi`; `Read_2002_One_Dot_Later_Returns_Set_But_Suppresses_Nmi`; `Write_2000_Nmi_Enable_During_Vblank_Raises_Nmi_Edge`; `Registers_Ignored_During_Warmup`; `Reset_Keeps_Oam_And_Ram_And_Rewarmups_Ppu` (fokus 5); `Ppu_Open_Bus_Decays`. `PpuVblNmiRomTests` (zestaw `ppu_vbl_nmi/rom_singles`, mapper 0, protokół blargg: `$6000`=`0x80` trwa, `0` zdał, inne = błąd; sygnatura `$6001-$6003` = `DE B0 61`, tekst od `$6004`): dziesięć plików `01-vbl_basics` … `10-even_odd_timing`, `vbl_nmi_timing` (7 plików) i `nmi_sync`. Czas biegu ograniczony do 10 sekund emulowanych.
- [ ] **Krok 2: Uruchom**; oczekiwane: czerwone.
- [x] **Krok 3: Zaimplementuj** PPU w zakresie wyżej. Stałe `ReadPhase`/`WritePhase` strój tak, by przeszły ROM-y; wartości końcowe zapisz w `NesRegionTiming` i w `docs/emulation/nes/nes.md` (powstaje w zadaniu 17).
- [x] **Krok 4: Uruchom testy**; testy PPU przechodzą; pominięcia ROM są opisane w `nes.md`.
- [x] **Krok 5: Punkt kontrolny.**

### Zadanie 6: PPU: tło, scroll i dostęp do pamięci

**Pliki:**
- Zmień: `Ppu2C02.cs`
- Utwórz: `Devices.Nes/NesPalette.cs`
- Test: `Devices.Nes.Tests/PpuBackgroundTests.cs`, `Machines.Nes.Tests/PpuRomTests.cs`

**Interfejsy:**
- Produkuje: `Ppu2C02.Frame` jako `ReadOnlySpan<uint>` 256×240 ARGB; `NesPalette.Ntsc` (64 wpisy ARGB; źródło wpisz w komentarzu i w `nes.md`).
- Zachowanie: rejestry `v`, `t`, `x`, `w` z inkrementacjami wg nesdev („PPU scrolling"): zapisy `$2005` i `$2006`, inkrement `v` przy `$2007` (1 lub 32), inkrement X-gruboziarnisty co 8 kropek, Y w kropce 256, kopiowanie poziome w kropce 257 i pionowe w kropkach 280–304 pre-render; potok pobrań kafli (NT, AT, wzorzec niski i wysoki) i rejestry przesuwne 16-bitowe; bufor odczytu `$2007` (odczyt poniżej `$3F00` zwraca bufor, `$3F00+` natychmiast, a bufor wypełniony nametable pod paletą); lustra palety `$3F10/$3F14/$3F18/$3F1C` → `$3F00/04/08/0C`; skala szarości (maska `$30`) i bity emfazy `$2001`; adresy pobrań idą przez `INesMapper.PpuRead` i `PpuAddressChanged`; nametable z mirroringu mappera.

- [x] **Krok 1: Napisz testy** `PpuBackgroundTests`: `Write_2006_Twice_Sets_V_And_Toggles_W`; `Write_2005_Sets_Fine_X_And_Coarse_X_In_T`; `Read_2007_Below_3F00_Is_Buffered_One_Read_Late`; `Read_2007_Palette_Is_Immediate_And_Buffer_Loads_Nametable_Under_It`; `Palette_Mirrors_3F10_To_3F00`; `Increment_32_When_2000_Bit2_Set`; `Background_Pixel_Color_Comes_From_Palette_Index` (tile 0 ze wzorcem wypełnionym, paleta `$3F01=$30`, piksel (0,0) w klatce = `NesPalette.Ntsc[0x30]`); `Fine_X_Scroll_Shifts_Output`; `ChrRam_Writable_Via_2007` (fokus). `PpuRomTests`: `blargg_ppu_tests_2005.09.15b` (palette_ram, sprite_ram, vbl_clear_time, vram_access), `ppu_read_buffer` (mapper 3), `ppu_open_bus`, `scrolltest`; wyniki w tabeli.
- [ ] **Krok 2: Uruchom testy przed implementacją.**
- [x] **Krok 3: Implementacja.** Zaimplementuj tło, przewijanie, bufor VRAM i paletę 64 kolorów. Test palety potwierdza czarny indeks $0F i jasny $30.
- [x] **Krok 4: Potwierdź zestaw ROM.** Testy projektu maszyny: 186 zaliczonych, 15 pominiętych, 0 błędów; pominięcia opisano w `nes.md`.
- [x] **Krok 5: Benchmark wstępny**. Benchmark Release potwierdził 0 B alokacji na zmierzonych ścieżkach.

### Zadanie 7: PPU: sprite'y, hit i przepełnienie

**Pliki:** zmień `Ppu2C02.cs`; test `Devices.Nes.Tests/PpuSpriteTests.cs`, `Machines.Nes.Tests/PpuSpriteRomTests.cs`.

**Interfejsy:** `Ppu2C02.Oam` (256 B, zapis przez `$2003/$2004` i DMA), `void OamDmaWrite(byte value)`.

**Zachowanie:** ocena sprite'ów w kropkach 65–256 z błędem flagi przepełnienia (zbyt dużo sprite'ów na linii, błędne przesuwanie indeksu), pobrania wzorców sprite'ów w kropkach 257–320, priorytet sprite/tło, odbicia, sprite 8×16 z bitem banku, sprite 0 hit (nie w kropce 255, nie przy lewej kolumnie ukrytej maską `$2001`), czytanie `$2004` w trakcie renderowania i przy czyszczeniu wtórnego OAM, bity atrybutów sprite'a (bity 2–4 zawsze 0 przy odczycie).

- [x] **Krok 1: Napisz testy** `PpuSpriteTests`: `Sprite0_Hit_Set_When_Opaque_Pixels_Overlap_At_Scanline_21_Dot_11` (sprite (x=10,y=20), piksel (0,0) nieprzezroczysty na nieprzezroczystym tle; po `RunTo` (21,10) flaga czysta, po (21,11) ustawiona; popraw o 1 kropkę, jeśli `sprite_hit_tests` 09 pokaże różnicę); `Sprite0_Hit_Never_At_Dot_255`; `Overflow_Flag_Set_On_Ninth_Sprite_On_A_Line`; `Overflow_Bug_Evaluates_Diagonal_After_Eight` (znany błąd sprzętu); `Sprite_Priority_Behind_Background`; `Flip_Horizontal_And_Vertical`; `Sprites_8x16_Use_Bank_From_Tile_Bit0`; `Oam_Attribute_Bits_2_To_4_Read_As_Zero`. `PpuSpriteRomTests`: `sprite_hit_tests_2005.10.05` (11), `sprite_overflow_tests` (5), `oam_read`, `oam_stress`.
- [ ] **Krok 2: Uruchom testy przed implementacją.**
- [x] **Krok 3: Implementacja.** Zaimplementuj generowanie obiektów, sprite 0 hit, przepełnienie i dostęp do OAM w zakresie pierwszego etapu.
- [x] **Krok 4: Potwierdź zestaw ROM.** Projekt maszyny przeszedł bez błędów; wyjątki ROM opisano w `nes.md`.
- [x] **Krok 5: Punkt kontrolny.**

### Zadanie 8: APU: licznik ramki, pulse, trójkąt, szum, mikser

**Pliki:**
- Utwórz: `Devices.Nes/Apu2A03.cs` (zastępuje atrapę), `Devices.Nes/ApuChannels.cs`, `Devices.Nes/NesMixer.cs`
- Test: `Devices.Nes.Tests/ApuTests.cs`

**Interfejsy:** `Apu2A03 : IMasterClocked`; `byte ReadRegister(ushort address)` i `void WriteRegister(ushort address, byte value)` dla `$4000-$4013`, `$4015`, `$4017`; `bool IrqLine`; `float Output()` (mikser nieliniowy); `void ClockCpuCycle()` na parzystych i nieparzystych cyklach wg nesdev („APU"). Mikser: `pulse_out = 95.88 / (8128 / (p1 + p2) + 100)` (0, gdy suma 0); `tnd_out = 159.79 / (1 / (t/8227 + n/12241 + d/22638) + 100)` (0, gdy wszystkie 0); suma i wejście `INesMapper.ExpansionAudio()`.

**Zachowanie:** długości z tabeli `10, 254, 20, 2, 40, 4, 80, 6, 160, 8, 60, 10, 14, 12, 26, 14, 12, 16, 24, 18, 48, 20, 96, 22, 192, 24, 72, 26, 16, 28, 32, 30`; wzorce pulse 12,5% `01000000`, 25% `01100000`, 50% `01111000`, 75% `10011111`; sweep (pulse 1 uzupełnienie do jedności, pulse 2 uzupełnienie do dwóch), wyciszenie przy okresie < 8 lub celu > `$7FF`; trójkąt 32 kroki 15…0, 0…15; szum 15-bitowy LFSR z trybem krótkim (odczyt bitu 6), tablica okresów NTSC `4, 8, 16, 32, 64, 96, 128, 160, 202, 254, 380, 508, 762, 1016, 2034, 4068` (PAL osobna tablica wg nesdev); licznik ramki: tryb 4-krokowy kroki w cyklach 3728,5 / 7456,5 / 11185,5 / 14914,5 z IRQ ramki na 14914–14915, tryb 5-krokowy 3728,5 / 7456,5 / 11185,5 / 18640,5 bez IRQ; zapis `$4017` resetuje licznik po 3 lub 4 cyklach (zależnie od parzystości) i przy trybie 5-krokowym natychmiast taktuje długości i obwiednie; odczyt `$4015` kasuje flagę IRQ ramki i nie zmienia zatrzasku magistrali; zapis `$4015` kasuje flagę DMC IRQ.

- [x] **Krok 1: Napisz testy** `ApuTests`: `Length_Table_Matches_Nesdev`; `Pulse_Duty_Sequences_Match_For_All_Four_Duties`; `Pulse_Muted_When_Period_Below_8`; `Sweep_Pulse1_Negate_Is_OnesComplement_Pulse2_TwosComplement`; `Triangle_Sequence_Is_15_Down_To_0_Then_0_Up_To_15`; `Noise_Lfsr_Starts_At_1_And_Short_Mode_Taps_Bit6`; `Frame_Counter_4Step_Irq_Raised_At_14914_Cycles`; `Frame_Counter_5Step_No_Irq`; `Write_4017_Resets_After_3_Or_4_Cycles`; `Read_4015_Clears_Frame_Irq`; `Mixer_Pulse_Only_Matches_Formula` (p1=15,p2=0 → 95.88/(8128/15+100) w tolerancji 1e-6); `Mixer_Tnd_Matches_Formula`; `Mixer_Silence_Is_Zero`. `ApuRomTests`: `blargg_apu_2005.07.30` (11), `apu_test` (rom_singles), `apu_reset`, `apu_mixer` (4, wynik wg zapisu w readme; wymaga oceny wzrokowej, wpisz „ręczne").
- [ ] **Krok 2: Uruchom testy przed implementacją.**
- [x] **Krok 3: Implementacja.** Zaimplementuj kanały APU, licznik ramki i mikser.
- [ ] **Krok 4: Potwierdź ROM-y APU i próby odsłuchowe.** Testy jednostkowe APU i miksera przeszły.
- [x] **Krok 5: Punkt kontrolny.** Testy APU przechodzą; ROM-y odsłuchowe pozostają opisane jako ręczna próba.

### Zadanie 9: DMC, DMA kradnące cykle i OAM DMA

**Pliki:**
- Zmień: `Apu2A03.cs` (DMC), `NesBus.cs`
- Utwórz: `Machines.Nes/NesDma.cs`
- Test: `Devices.Nes.Tests/DmcTests.cs`, `Machines.Nes.Tests/NesDmaTests.cs`, `Machines.Nes.Tests/DmaRomTests.cs`

**Interfejsy:** `Apu2A03.DmcDmaRequest` (adres próbki i znacznik „załaduj" lub „przeładuj"); `NesDma` obsługuje `$4014`, DMC DMA i ich nakładanie, wstrzymując CPU przez `Cpu6502.Rdy` i wykonując własne odczyty/zapisy przez magistralę.

**Zachowanie wg nesdev („DMA"):** OAM DMA 513 cykli (514, gdy rozpoczęte w cyklu nieparzystym), 256 par odczyt/zapis do `$2004`; DMC DMA kradnie 4 cykle (3 i 2 w szczególnych przypadkach: zapis, nałożenie z OAM DMA), wstrzymany cykl CPU wykonuje atrapowy odczyt z adresu CPU z efektami ubocznymi na `$2002`, `$2007`, `$4016`, `$4017` (podwójny odczyt kontrolera); DMC: tablica częstotliwości NTSC `428, 380, 340, 320, 286, 254, 226, 214, 190, 160, 142, 128, 106, 84, 72, 54`, tryb pętli, IRQ po końcu próbki, przesuwnik bitów i licznik 7-bitowy wyjścia.

- [x] **Krok 1: Napisz testy** `NesDmaTests`: `Oam_Dma_Takes_513_Cycles_Started_On_Even_Cycle` i `..._514_..._Odd_Cycle`; `Oam_Dma_Copies_256_Bytes_From_Page_To_Oam`; `Dmc_Dma_Steals_Four_Cycles_Typically`; `Dmc_Dma_Dummy_Read_Of_4016_Double_Clocks_Controller` (fokus: znany błąd odczytu kontrolera); `Dmc_Dma_During_Oam_Dma_Costs_Extra_Cycles`. `DmcTests`: `Rate_Table_Ntsc_Matches_Nesdev`, `Output_Level_Saturates_At_0_And_127`, `Loop_Restarts_Sample`, `Irq_Raised_At_End_When_Enabled_And_Not_Looping`. `DmaRomTests`: `sprdma_and_dmc_dma`, `dmc_dma_during_read4`, `dmc_tests`, `cpu_dummy_reads` (mapper 3).
- [ ] **Krok 2: Uruchom testy przed implementacją.**
- [x] **Krok 3: Implementacja.** Zaimplementuj DMC i OAM DMA, w tym przejęcie cykli odczytu i obsługę obu źródeł DMA.
- [x] **Krok 4: Potwierdź zestaw ROM.** Testy DMA 15/15, projekt maszyny 186 zaliczonych/15 pominiętych/0 błędów; ROM-y pominięte opisano w `nes.md`.
- [x] **Krok 5: Punkt kontrolny.**

### Zadanie 10: Wyjście dźwięku

**Pliki:** utwórz `Devices.Nes/NesAudioResampler.cs`; test `Devices.Nes.Tests/NesAudioResamplerTests.cs`.

**Interfejsy:** `public sealed class NesAudioResampler : IAudioStreamSource` (`int SampleRate`, `int ReadSamples(Span<short> destination)`), z ringiem o stałym rozmiarze bez alokacji; `void Push(float sample, long cpuCycle)`.

**Zachowanie:** wejście = jedna próbka na cykl CPU (1 789 773 Hz NTSC, 1 662 607 Hz PAL), wyjście 44 100 Hz, rozcieńczanie z ograniczeniem pasma (filtr wysokoprzepustowy ok. 37 Hz i niskoprzepustowy ok. 14 kHz jak sprzęt, plus przesunięcie DC); przy niedopełnieniu zwraca ciszę, przy przepełnieniu odrzuca najstarsze.

- [x] **Krok 1: Napisz testy:** `Constant_Input_Converges_To_Zero_After_HighPass`; `Output_Rate_Matches_44100_Per_Second_Of_Cpu_Time_Ntsc_And_Pal` (liczba próbek z 1 s czasu CPU ±1, dla obu regionów; fokus 5); `Underrun_Returns_Silence`; `Square_Wave_Fundamental_Preserved`; `Push_Allocates_Nothing`.
- [ ] **Krok 2: Uruchom testy przed implementacją.**
- [x] **Krok 3: Implementacja.** Zaimplementuj resampling 44,1 kHz i wyjście mono do sesji.
- [x] **Krok 4: Uruchom testy resamplera.** Zestaw testów urządzeń NES przeszedł.
- [x] **Krok 5: Punkt kontrolny.** Testy resamplera i audio przechodzą.

### Zadanie 11: Mappery UxROM, CNROM, AxROM

**Pliki:** utwórz `Devices.Nes/Mappers/Uxrom.cs`, `Cnrom.cs`, `Axrom.cs`; zmień `NesMapperFactory.cs`; test `Devices.Nes.Tests/MapperTests.cs`.

**Zachowanie** (nesdev „UxROM", „CNROM", „AxROM"): mapper 2: bank 16 KiB w `$8000`, ostatni stały w `$C000`, konflikt magistrali (zapisana wartość ANDowana z bajtem ROM pod adresem zapisu), submapper 1/2 wg NES 2.0; mapper 3: bank CHR 8 KiB, konflikt magistrali; mapper 7: bank PRG 32 KiB, ekran jednobankowy wybierany bitem 4; CHR-RAM tam, gdzie brak CHR-ROM.

- [x] **Krok 1: Napisz testy:** `Uxrom_Switches_Low_16K_And_Fixes_Last_Bank`; `Uxrom_Bus_Conflict_Ands_Value_With_Rom_Byte`; `Cnrom_Switches_8K_Chr_Bank`; `Axrom_Switches_32K_Prg_And_Single_Screen_Mirroring`; `Axrom_Has_Chr_Ram`; `Factory_Creates_Mappers_2_3_7`.
- [ ] **Krok 2: Uruchom testy przed implementacją.**
- [x] **Krok 3: Implementacja.** Zaimplementuj mappery UxROM, CNROM i AxROM.
- [x] **Krok 4: Uruchom testy mapperów.** Zestaw testów urządzeń NES przeszedł.
- [x] **Krok 5: Punkt kontrolny.** Testy mapperów przechodzą.

### Zadanie 12: Pamięć bateryjna PRG-RAM

**Pliki:** zmień NROM i mappery; utwórz `Machines.Nes/NesBatteryFile.cs`; test `Machines.Nes.Tests/NesBatteryTests.cs`.

**Zachowanie** (wzór: `.srm` w Mega Drive): `BatteryRam` zapisywane obok ROM-u jako `<nazwa>.sav` po dwóch sekundach bez zapisów, przy wysunięciu, cyklu zasilania i zwolnieniu; wczytywane przy wsunięciu tylko przy dokładnym rozmiarze; `MediaLocks` (slot `sram`), `MediaFileVersion`; zmieniony z zewnątrz plik nigdy nie jest nadpisany, zapis idzie do `<nazwa>.conflict-<czas>.sav`.

- [x] **Krok 1: Napisz testy:** `Save_Written_Beside_Rom_After_Delay`; `Wrong_Size_Save_File_Is_Ignored`; `Externally_Changed_Save_Goes_To_Conflict_File`; `BatteryRamIsExclusiveAndAnExternalEditCreatesAConflictCopy` (w testach modułu).
- [ ] **Krok 2: Uruchom testy przed implementacją.**
- [x] **Krok 3: Implementacja.** Zaimplementuj zapisy PRG-RAM z kontrolą wersji pliku i wyłącznością slotu SRAM.
- [x] **Krok 4: Potwierdź wszystkie testy baterii.** Testy baterii w projekcie maszyny przechodzą w pełnym zestawie 186/201.
- [x] **Krok 5: Punkt kontrolny.**

### Zadanie 13: `NesMachine`, sterowanie klatką i stan zapisu

**Pliki:** zmień `NesMachine.cs`; utwórz `Machines.Nes/NesMachineSnapshot.cs`; test `Machines.Nes.Tests/NesMachineTests.cs`.

**Interfejsy:** `NesMachine.Create(NesProfile, byte[]? file)`; `Reset()` (przycisk), `PowerCycle()`; `void StepFrame()` (do końca klatki PPU, nie stałej liczby cykli, bo klatka NTSC ma 29780,5 cykla); `CopyFrameTo(Span<uint> argb)` (`IMachineFrameDisplay`, 256×240, współczynnik 8:7); `NesMachineSnapshot Capture()` i `void Restore(NesMachineSnapshot)` obejmujące CPU, magistralę, PPU, APU, DMA, mapper, pady, zegar nadrzędny, bufory dźwięku.

- [x] **Krok 1: Napisz testy:** `StepFrame_Advances_The_Frame_Count_By_Exactly_One`; `StepFrame_Runs_The_Ppu_At_The_Region_Ratio_To_The_Cpu` (NTSC 29780,5 i PAL 33247,5 cyklu CPU na klatkę); `Capture_Restore_Mid_Frame_Continues_Identically` (hasz 3 następnych klatek i próbek identyczny; fokus 4); `Capture_Restore_Mid_Oam_Dma_Continues_Identically` (fokus 4); `PowerCycle_Resets_Ram_And_Reset_Keeps_Ram` (fokus 5).
- [ ] **Krok 2: Uruchom testy przed implementacją.**
- [x] **Krok 3: Implementacja.** Zaimplementuj budowę maszyny, odtwarzanie stanu, reset i krokowanie do końca klatki.
- [x] **Krok 4: Uruchom testy maszyny i urządzeń.** Pełny projekt testów maszyny: 186 zaliczonych, 15 pominiętych, 0 niezaliczonych; zestaw testów urządzeń: 224/224. Testy obejmują zapis stanu w środku DMA.
- [x] **Krok 5: Punkt kontrolny.** Pełny projekt testów maszyny obejmuje krok klatki i odtwarzanie stanu w środku DMA.

### Zadanie 14: Zestawy ROM i tablica wyników

**Pliki:** utwórz `Machines.Nes.Tests/RomSuite/BlarggRunner.cs`, `RomSuiteTests.cs`, `AccuracyCoinTests.cs`.

**Zachowanie:** `BlarggRunner.Run(string romPath, int maxEmulatedSeconds)` uruchamia ROM przez `NesMachine`, czyta protokół `$6000-$7FFF` i zwraca `(int Status, string Text)`; `AccuracyCoinTests` uruchamia `AccuracyCoin.nes` (NROM), pozwala mu przejść wszystkie testy i odczytuje wynik z ekranu (dekodowanie nametable z tekstem; format wg README AccuracyCoin); liczby zdał/oblał trafiają do tabeli w `docs/emulation/nes/nes.md` (zadanie 17), bez progu zaliczenia: wynik jest obserwacją, a każdy nowy czerwony test musi mieć opisaną przyczynę.

- [x] **Krok 1: Napisz testy:** `Runner_Reports_Pass_For_A_Synthetic_Rom_Writing_0_To_6000` (syntetyczny ROM zbudowany w teście), `Runner_Times_Out_Gracefully`.
- [ ] **Krok 2: Uruchom testy przed implementacją.**
- [x] **Krok 3: Implementacja.** Dodaj runner blargg i zbieranie wyniku AccuracyCoin do raportu.
- [ ] **Krok 4: Uruchom ROM-y z zadań 5–9 i AccuracyCoin oraz zapisz wyniki.** Przebiegi wykonano i wyniki zapisano w `nes.md`, w tym 122/147 AccuracyCoin po poprawkach próbkowania `$4016` i PPU; test kontrolera oraz `Scanline0Sprites` przechodzą. Krok pozostaje otwarty, bo przyczyny i plan naprawy 25 pozostałych przypadków nie są ustalone dla każdego zachowania.
- [ ] **Krok 5: Punkt kontrolny.**

### Zadanie 15: Moduł WPF i sesja

**Pliki:**
- Utwórz: `Modules.Nes/NesModule.cs`, `Services/NesEmulatorSession.cs`, `NesViewModel.cs`, `Resources/NesTemplates.xaml`
- Zmień: `src/WpfApp4/appsettings.json`, `src/WpfApp4/WpfApp4.csproj` (kopiowanie zależności, wzór `_MegaDriveDeps` w wierszach 74, 117, 207), `src/WpfApp4/Resources/Strings.resx` i `Strings.pl.resx`, `tests/WpfApp4.Tests/ModuleLoaderTests.cs` (wpis i lista modułów w wierszu 326), `TargetDeviceProfileCatalog` (profil pada NES)
- Test: `tests/Modules/WpfApp4.Modules.Nes.Tests`

**Interfejsy:** `NesModule : IAppModule` z `ModuleId = "nes"`, `Name = "Nintendo Entertainment System"`, `Order` wolny numer po MegaDrive; `NesEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IDisposable` (wzór: `MegaDriveEmulatorSession`; `FrameWidth` 256, `FrameHeight` 240, `ClockHz` = `CpuClockHz`, `CpuArchitecture` „Ricoh 2A03", `MaximumDebugAddress` `0xFFFF`, `StateFileExtension` `.nesstate`); `NesViewModel : RasterMachineViewModel, IEmulatorJoystickController, IEmulatorCartridgeController` (`JoystickPorts` [1, 2]; `fire` = przycisk A); filtr okna `.nes` przez `FileDialogs.Show`; odtwarzacz dźwięku `WinMmPcmPlayer`; `StepFrame` kończy się na końcu klatki PPU.

- [x] **Krok 1a: Dodaj testy sesji.** Testy obejmują wsunięcie ROM-u tylko do odczytu, zachowanie starej maszyny po błędzie mappera, profil PAL, odtwarzanie stanu, mapowanie nazw przycisków, bezpieczny odczyt debuggera i zapis konfliktowy baterii.
- [x] **Krok 1b: Dodaj osobne testy** mapowania `fire` na A oraz wpisu NES i obu tłumaczeń `Nav_Nes` w `ModuleLoaderTests`; testy modułu i lokalizacji przechodzą.
- [ ] **Krok 2: Uruchom**; oczekiwane: czerwone.
- [x] **Krok 3a: Zaimplementuj moduł WPF i sesję.** Dodano dwa zestawy napisów, widok, rejestrację `IAppModule` oraz kopiowanie zależności. Host ładuje NES przez automatyczne wykrywanie modułów.
- [x] **Krok 3b: Uzupełnij integrację pada hosta.** Sesja czyta pada hosta wg zapisanych przypisań NES.
- [ ] **Krok 3c: Dodaj jawny wpis `nes` w `appsettings.json` (`App:Modules:Entries`).** Wpisu nie ma; moduł ładuje się przez `EnableAutoDiscovery`. Pozostałe maszyny mają jawne wpisy.
- [x] **Krok 4a: Uruchom testy sesji modułu.** Zaliczono 9/9.
- [x] **Krok 4b: Uruchom testy hosta** po objęciu NES przez `ModuleLoaderTests`; testy rejestracji, fokusowania ekranu i kontraktu MCP przechodzą.
- [x] **Krok 5a: Uruchom aplikację i ROM przez MCP.** Maszyna `nes` była widoczna, kartridż `nestest.nes` został włożony, licznik PPU przekroczył 22 tys. klatek, debugger odczytał PC `$C291`.
- [x] **Krok 5b: Zweryfikuj obraz.** Na zrzucie działającej aplikacji widać menu testowe `nestest.nes`, debugger i podgląd CPU.
- [x] **Krok 5c: Potwierdź wynik pełnej próby uruchomionej z menu ROM-u.** Ekran działającego `nestest.nes` pokazuje `OK` przy „Run all tests” i każdej widocznej kategorii.

### Zadanie 16: MCP: przyciski pada, podglądy PPU i debugger

**Pliki:** zmień `src/WpfApp4.Abstractions/Services/EmulatorExtensionContracts.cs`; moduł MCP w aplikacji (znajdź wyszukaniem `emulator_control` w `src/WpfApp4`); `NesEmulatorSession`; testy kontraktu obok istniejących testów MCP.

**Interfejsy:** `IEmulatorNesController` w `EmulatorExtensionContracts.cs`: `bool SetButtons(int port, IReadOnlyList<string> buttons)` (wzorzec „trzymane do zwolnienia”, jak `set_joystick`; nazwy: `A`, `B`, `Select`, `Start`, `Up`, `Down`, `Left`, `Right`), `ReadPpuState()` (`EmulatorNesPpuState`: linia, kropka, licznik klatek, `v`, `t`, `x`, `w`, NMI, renderowanie) oraz `CapturePpuPalette()` (32 bajty), `CapturePpuOam()` (256 bajtów), `CapturePpuNametables()` (4096 bajtów) i `CapturePpuPatterns()` (8192 bajty). Akcje `emulator_control`: `nes_set_buttons`, `nes_ppu_state`, `nes_ppu_palette`, `nes_ppu_oam`, `nes_ppu_nametables`, `nes_ppu_patterns`. Debugger 6502 z `debug_*` obejmuje `$0000-$FFFF` bez efektów ubocznych przy `debug_read_memory` (nie dotyka `$2002`, `$2007`, `$4015`, `$4016/$4017`).

- [x] **Krok 1: Napisz testy:** `NesSetButtons_HoldsUntilEmptyListAndRejectsUnknownNames`, `NesPpuState_ActionReportsCurrentRaster`, `NesPpuMemoryActions_ReturnBase64Captures`, `ToolsList_EmulatorControlSchema_DeclaresDebuggerAndStateActions` (testy MCP); `NamedButtonsAreHeldUntilClearedAndAnUnknownNameDoesNotChangeThem`, `DebugReadsDoNotAdvanceThePpuOrTheMachineClock` (testy modułu).
- [ ] **Krok 2: Uruchom testy przed implementacją.**
- [x] **Krok 3a: Wystaw pada i stan PPU.** `IEmulatorNesController` udostępnia `nes_set_buttons` i `nes_ppu_state`. Wspólny debugger odczytuje RAM i ROM przez API bez skutków ubocznych. Akcje są opisane w [mcp-coverage.md](../../../mcp-coverage.md).
- [x] **Krok 3b: Dodaj pozostałe podglądy PPU.** MCP udostępnia kopie bajtowe palety, OAM, nametables i pattern tables w base64.
- [x] **Krok 4: Potwierdź cały zestaw testów MCP.** Testy sesji, schematu i czterech akcji PPU przechodzą; runtime zwrócił oczekiwane długości wszystkich buforów.
- [x] **Krok 5a: Sprawdź pracę PPU i debugger w aplikacji.** MCP zwrócił licznik klatek i PC podczas działania `nestest.nes`.
- [x] **Krok 5b: Sprawdź pozostałe podglądy, wejście i logi** w działającej aplikacji. `nes_set_buttons` z `Down` przytrzymanym przez 1,5 s przesunęło kursor z „Run all tests” do „Immediate tests”; `[]` zwolniło pad; cztery akcje PPU zwróciły poprawne rozmiary. Klawiatura działa po ustawieniu fokusu ekranu. Windows nie zgłaszał fizycznego kontrolera XInput, więc sprzętowego pada nie zweryfikowano.

### Zadanie 17: Wydajność, dokumentacja i checklista

**Pliki:** utwórz `docs/emulation/nes/nes.md`, `tests/Emulation/WpfApp4.Emu.Machines.Nes.Tests/NesPerformanceBenchmarkTests.cs`; zmień `docs/emulation/machine-capabilities-checklist.json` (przez skrypt), `docs/emulation/machines-roadmap.md`, `docs/architecture.md`, `docs/README.md`, `docs/emulation/nes/specs/2026-12-11-nes-design.md` (stan etapu 1), ten plan (stan).

- [x] **Krok 1: Benchmark** wzorowany na `C64PerformanceBenchmarkTests` i testu Mega Drive: Release, najlepszy z pięciu przebiegów, 0 B alokacji. Wyniki znajdują się w `nes.md`; pomiar nie wykazał potrzeby zmian gorących ścieżek.
- [x] **Krok 2: Checklista.** Dodano `nes` z profilami `nes-ntsc` i `nes-pal` oraz formatem `.nes`. Statusy ustawiono skryptem. `validate` potwierdził strukturę i wpis w roadmapie (24 maszyny).
- [x] **Krok 3a: Opisz zaimplementowany zakres.** [Dokumentacja NES](../nes.md) zawiera profile, media, ograniczenia, znane pominięcia ROM, fazy `ReadPhase`/`WritePhase`, źródło palety i MCP. Dodano wpisy do roadmapy, architektury i indeksów.
- [x] **Krok 3b: Zapisz wyniki zestawu ROM.** Pełny projekt maszyny z `NESREF_DIR` wskazującym `roms/nes`: 186 zaliczonych, 15 pominiętych, 0 niezaliczonych. AccuracyCoin: 122/147 zaliczone; testy `ControllerStrobing` i `Scanline0Sprites` przechodzą, 25 pozostałych rozbieżności opisano w `nes.md`. Benchmark dla 64 sprite’ów: 2,983 → 2,987 ms/klatkę, 0 B alokacji. Próby audio wymagające odsłuchu pozostają niepotwierdzone.
- [ ] **Krok 4: Pełna weryfikacja:** build 0/0, `scripts/validate-docs.ps1` oraz `emulation-checklist.ps1 validate` są zielone. Pełny zestaw testów ma 11 niezaliczonych poza NES (lista w sekcji [Stan](#stan)); wymagane jest pełne zielone uruchomienie przed zamknięciem punktu kontrolnego.
- [x] **Krok 5a: Zapisz dotychczasowe wyniki.** Tabela w sekcji [Stan](#stan) odnotowuje kompilację, zaliczone testy, pominięcia i uruchomienie ROM-u przez MCP.
- [ ] **Krok 5b: Uzupełnij raport końcowy** po pełnej weryfikacji. Nie commituj bez prośby.

---

## Kryteria ukończenia etapu 1

- `nestest` zgodny z logiem co do wiersza, ROM-y blargg z mapperem 0 z zadań 5–9 przechodzą lub mają w `nes.md` opisaną przyczynę i plan.
- Maszyna działa w aplikacji (NTSC, PAL), ma dźwięk, zapis stanu, pamięć bateryjną, sterowanie i podglądy przez MCP.
- Build bez ostrzeżeń, wszystkie testy zielone, dokumentacja i checklista zsynchronizowane.

## Źródła

- nesdev wiki: PPU frame timing, PPU registers, PPU scrolling, PPU sprite evaluation, NMI, APU, APU frame counter, APU mixer, DMA, CPU interrupts, iNES, NES 2.0, mappery UxROM, CNROM, AxROM, „Open bus behavior".
- Programy testowe: `nestest`, blargg (`nes-test-roms`), AccuracyCoin, w `_nesref` poza repo.
