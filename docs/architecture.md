# Architektura WpfApp4 w skrócie

Ten plik pokazuje warstwy projektu, główne zależności i miejsca, w których szukać szczegółów. Opisy działających maszyn i funkcji są w [indeksie emulacji](emulation/README.md).

## 1. Cztery warstwy (zależności idą tylko w dół)

```
 Aplikacja        src/WpfApp4                 okno główne, serwer MCP, ustawienia, ładowanie modułów
     │
 Moduły UI        src/Modules/*               po jednym na maszynę lub funkcję: widoki + ViewModel
     │
 Kontrakty        src/WpfApp4.Abstractions    wspólne interfejsy aplikacji (nawigacja, język, rozszerzenia)
     │
 Emulacja         src/Emulation/*             procesory, maszyny, układy, nośniki, muzyka — bez WPF
```

Zasada: **emulacja nie zna WPF**, moduł UI nie zawiera logiki sprzętu. Dzięki temu emulację da się testować bez okna.

## 2. Projekty emulacji

| Rodzaj | Projekty `WpfApp4.Emu.*` | Rola |
|---|---|---|
| Procesory | `Cpu.Mos6502`, `Cpu.Z80`, `Cpu.I8080`, `Cpu.M6809`, `Cpu.M68000`, `Cpu.I8086`, `Cpu.I80286`, `Cpu.I80386` | rdzenie CPU bez zależności od UI |
| Rdzeń CDP1802 | `Cpu.Cdp1802` | samodzielny, testowany rdzeń CDP1802 i wariantów AC; bez modułu maszyny WPF: [dokumentacja](emulation/chips/processors/cdp1802/README.md) |
| Baza Custom CPU | `Cpu.Framework` (`CpuBase`, `OpcodeTable`), `Cpu.I8085` (`Intel8080Cpu`, `Intel8085Cpu`) | wspólna klasa bazowa z tabelą opkodów i punktami nadpisania dla nowych procesorów oraz pilot 8080/8085; jeszcze bez maszyny: [dokumentacja](emulation/custom-cpu-framework.md) |
| Partie urządzeń | `Machine` (`Emu.Runtime`) liczy takty urządzeń partiami, gdy magistrala ma `IDeviceAccessSync`; magistrala z `IPendingInterruptSource` (AT) wymusza wysunięcie partii, gdy PIC ma żądanie, a CPU może je przyjąć | bez tego krótkie okno STI mija między partiami |
| Maszyny | `Machines.C64`, `C128`, `Vic20`, `Pet`, `Plus4`, `Atari800`, `ZxSpectrum`, `Msx`, `Cpc`, `Cpm`, `Kaypro`, `Trs80`, `Apple1`, `Apple2`, `Console6502`, `Console68000`, `SinclairQl`, `Macintosh`, `AtariSt`, `MegaDrive`, `GameBoy`, `Nes`, `AppleLisa`, `Amiga`, `X68000`, `Pc` | procesor + pamięć + układy; szczegóły i luki: [dokumentacja maszyn](emulation/README.md) |
| Układy i urządzenia | `Devices.MosTechnology`, `Devices.Motorola`, `Devices.Nec`, `Devices.WesternDigital`, `Devices.TexasInstruments`, `Devices.Zilog`, `Devices.Floppy`, `Devices.Commodore`, `Devices.Ay`, `Devices.Pokey`, `Devices.GameBoy`, `Devices.Nes`, `Devices.Printers`, `Devices.Pc`, `Devices.Network` | układy według producenta oraz komponenty platform; inwentarz: [dokumentacja układów](emulation/chips/README.md) |
| Nośniki | `Media.Commodore`, `Media.Amstrad`, `Media.Pc` | obrazy dysków i taśm |
| Muzyka | `Music.Sid`, `Ay`, `Sap`, `AdLib`, `Paula`, `Trackers`, `Contracts` | odtwarzanie formatów muzycznych; [indeks projektów audio](emulation/music/README.md) |
| Wspólne | `Emu.Abstractions`, `Emu.Runtime`, `Cbm.Hosting` | kontrakty emulacji, pętla uruchomieniowa |

| Demonstracje układów | `ChipDemos` | demonstracje i testery bez WPF |
| Konfiguracja PC | `Machines.Pc.Configuration`, `Machines.Pc.Mapping` | płyty, karty, zasoby i mapowanie sprzętu; szczegóły: [specyfikacja kart](emulation/specs/2026-12-02-card-resource-layer-design.md) |
| Konfigurator | `src/Modules/WpfApp4.Modules.Configurator` | moduł UI korzystający ze wspólnych kontraktów konfiguracji |

Projekty modeli układów mają nazwę producenta w `Devices.<Producent>`; współdzielone mechanizmy bez producenta, takie jak obsługa stacji dyskietek, mają nazwę domenową (`Devices.Floppy`). Integracja specyficzna dla komputera pozostaje w projekcie platformy.

## 3. Jak działa jedna maszyna

1. Moduł (np. `Modules.Vic20`) rejestruje **scoped** sesję i ViewModel.
2. `MachineInstances` tworzy kopie: tę samą maszynę można dodać wiele razy (`vic20`, `vic20-2`).
3. Kafelek na stronie startowej pojawia się, gdy ViewModel implementuje `IEmulatorRuntimeController`.
4. Sterowanie z zewnątrz idzie przez serwer MCP (`emulator_control`, `machines_control` …), a nie przez osobne ścieżki.
5. Ustawienia obrazu (`IEmulatorDisplayOptions`) każdej kopii są zapisywane w `UserSettings.MachineDisplays` pod kluczem kopii (`c64-2`), przywracane przy otwarciu i usuwane razem z kopią (`MachineInstances`).

## 4. Rozszerzenia

Samodzielne uruchamianie rdzeni CPU opisuje [pracownia CPU](emulation/cpu-workbench.md).
Korzysta ona ze wspólnego monitora procesora dostępnego również w debuggerach maszyn.

Rozszerzenia maszyn są opisywane przez wspólne kontrakty. Projekt i zakres migracji opisuje [specyfikacja deklaratywnych rozszerzeń](emulation/specs/2026-12-02-declarative-extensions-design.md).

## 5. Konfiguracja PC

Konfigurator korzysta z `IEmulatorConfigurationController`. Moduły o stałych
profilach udostępniają je przez wspólne klasy `ProfileConfiguredMachineViewModel`
i `ProfileConfiguredRasterMachineViewModel`; moduły z edytowalnym sprzętem
zachowują własne kontrolery.

Konfiguracja PC korzysta z modeli płyt, kart, zasobów i wspólnego kontrolera. Zakres implementacji opisują [zadanie T17](import/t17-configurator.md) oraz [specyfikacja warstwy kart](emulation/specs/2026-12-02-card-resource-layer-design.md).

## 6. Zasady utrzymania

- ROM-y nie trafiają do repozytorium; testy zależne od lokalnych ROM-ów pomijają się, gdy ich brakuje.
- Zmiana emulowanej maszyny aktualizuje [checklistę możliwości](emulation/machine-capabilities-checklist.json) i [roadmapę](emulation/machines-roadmap.md).
- Zmiana architektury aktualizuje ten dokument. Szczegóły procesów weryfikacji są w `AGENTS.md` i `src/Emulation/AGENTS.md`.

## 7. Gdzie czego szukać

| Chcę… | Patrz |
|---|---|
| dodać maszynę | `machines-roadmap.md`, `scripts/emulation-checklist.ps1 new` |
| dodać rozszerzenie | `emulation/specs/2026-12-02-declarative-extensions-design.md` |
| konfiguracja PC | [specyfikacja kart](emulation/specs/2026-12-02-card-resource-layer-design.md), [zadanie T17](import/t17-configurator.md) |
| dodać kartę PC | `emulation/specs/2026-12-02-card-resource-layer-design.md` (moduł: `src/Modules/WpfApp4.Modules.Pc`, presety podstawowe w `Machines.Pc.Mapping/PcModuleConfigurations.cs`) |
| nośniki PC (dyskietki, XT-IDE) | `Modules.Pc/Services/PcEmulatorSession.Media.cs`, `RawHardDiskImage` (zapis z `MediaFileVersion`) |
| sterować aplikacją | skill `wpfapp4-runtime-mcp` (`.agents/skills/`), katalog narzędzi MCP w jego `MCP-TOOLS.md` |
| śledzić import x86 | narzędzia `wpfapp4-import`, `docs/import/` |
| maszyny i urządzenia | [indeks emulacji](emulation/README.md) i [inwentarz układów](emulation/chips/README.md) |
| sterować aplikacją | skill `wpfapp4-runtime-mcp` (`.agents/skills/`), katalog narzędzi MCP w jego `MCP-TOOLS.md` |
| śledzić import x86 | narzędzia `wpfapp4-import`, [dokumentacja importu](import/README.md) |
