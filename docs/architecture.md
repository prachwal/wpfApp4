# Architektura WpfApp4 w skrócie

Ok. 173 tys. linii C# (127 tys. kod, 45 tys. testy) + 8,6 tys. XAML. Ten plik to mapa: co jest czym i od czego zależy.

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

## 2. Co jest w emulacji (~79 tys. linii, ponad połowa projektu)

| Rodzaj | Projekty `WpfApp4.Emu.*` | Rola |
|---|---|---|
| Procesory | `Cpu.Mos6502`, `Cpu.Z80`, `Cpu.I8080`, `Cpu.M6809`, `Cpu.M68000` (rdzeń MC68000 używany przez maszynę edukacyjną `Machines.Console68000`), `Cpu.I8086`, `Cpu.I80286` (286 z trybem chronionym; maszyna AT w `Machines.Pc`), `Cpu.I80386` (386: 32-bit, tryb chroniony, V86, stronicowanie, hak 387; rozszerzony o warianty 80486DX/SX/DX2; `Pc386Machine` obsługuje profile Generic PC 386 i 486). Testy wariantów 80486 są w osobnym `WpfApp4.Emu.Cpu.I80486.Tests` i korzystają ze wspólnego rdzenia | sam procesor, bez maszyny |
| Partie urządzeń | `Machine` (`Emu.Runtime`) liczy takty urządzeń partiami, gdy magistrala ma `IDeviceAccessSync`; magistrala z `IPendingInterruptSource` (AT) wymusza wysunięcie partii, gdy PIC ma żądanie, a CPU może je przyjąć | bez tego krótkie okno STI mija między partiami |
| Maszyny | `Machines.C64`, `Vic20`, `Pet`, `Plus4`, `Atari800`, `ZxSpectrum`, `Msx`, `Cpc`, `Cpm`, `Kaypro`, `Trs80`, `Apple1`, `Console6502`, `Console68000`, `SinclairQl`, `Macintosh`, `AtariSt`, `MegaDrive`, `AppleLisa`, `Amiga`, `X68000`, `Machines.Pc` (IBM PC/XT/AT i Generic PC 386/486: `PcMachine`, `PcAtMachine`, `Pc386Machine`; Generic PC 386 używa 80386, a Generic PC 486 wariantów 80486 na `AtBus`, RAM do 64 MiB, A20 przez 8042 i port 92h). `SinclairQl` składa Cpu68000 z 20-bitową magistralą, ZX8301 i ZX8302; 68008 bus timing/contention jest ograniczony, zob. `docs/emulation/sinclair-ql.md`. `Macintosh` używa Cpu68000, resetowego overlay, wspólnego VIA 6522 i SCC 8530, HLE klawiatury, RTC, IWM z napędem Sony, myszy i framebufferu mono; System 4.1 uruchamia się na profilu Plus, System 6/7 i profile 128K/512K nie są zweryfikowane, a SCSI nie jest zaimplementowane, zob. `docs/emulation/macintosh-classic.md`. `AtariSt` składa Cpu68000, Shifter, MFP, YM2149, IKBD/ACIA i DMA/FDC; host audio i sektorowe dyski są dostępne, ale emulator nie jest cycle-exact, zob. `docs/emulation/atari-st.md`. `MegaDrive` łączy Cpu68000/Z80, VDP Mode 5, PSG i uproszczony YM2612; timing DMA i FM pozostają przybliżone, zob. `docs/emulation/megadrive.md`. `AppleLisa` używa segmentowego MMU i monochromatycznego framebufferu; napędy, klawiatura i start ROM-u nie są jeszcze obsługiwane, zob. `docs/emulation/apple-lisa.md`. `Amiga` składa Cpu68000, częściowy OCS bus z CIA8520, custom interrupts, LoRes Denise oraz Paula audio/UART; DMA arbitraż i boot pozostają ograniczone, a UART korzysta ze wspólnego bajtowego kabla, zob. `docs/emulation/amiga.md`. `X68000` ma magistralę 24-bit z IPL reset overlay, RAM/SRAM, MFP, SCC, PPI 8255, RTC RP5C15, HLE klawiatury i częściowy bitmapowy renderer TVRAM; pełne timingi CRTC, kompozycja GVRAM, dyski, audio i Human68k pozostają poza MVP, zob. `docs/emulation/x68000.md` | procesor + pamięć + układy = komputer |
| Układy wspólne | `Devices.C64`, `Devices.Ay`, `Devices.Pokey` (POKEY: Atari i format SAP), `Devices.Printers`, `Devices.Pc` (PIC (także kaskada AT `CascadedPic8259`), PIT, PPI, DMA (także AT `AtDmaController`), głośnik, POST; import T11; karty T12: Sound Blaster, Covox, LPT1, port gier, próbkowanie głośnika; T16 etap 3: ATAPI CD-ROM `AtapiCdController`, wpięty w `AtBus` na drugim kanale IDE tylko, gdy konfiguracja ma `cdrom-image` na `cd0`, zob. `docs/emulation/atapi-cdrom.md`), `Devices.Network` (T16 etapy 4-5: karta NE2000 `Ne2000` na DP8390, `INetworkBackend` z `net-none`, `net-hub` (`VirtualEthernetHub`, ramki w pamięci) i `net-slirp` (własny SLIRP); hub i SLIRP tworzy `ConsentGatedBackend` dopiero po zgodzie użytkownika w panelu, a każde gniazdo, rozwiązanie nazwy i ping przechodzi przez `HostNetworkGate` (polityka adresów, portów, limitów; wyjątki tylko z ustawień `Network:*`); wpięta w `AtBus` tylko, gdy konfiguracja ma kartę `ne2000`; zob. `docs/emulation/ne2000.md`, `docs/emulation/network-security-review.md`) | współdzielone przez kilka maszyn |
| Nośniki | `Media.Commodore`, `Media.Amstrad`, `Media.Pc` | dyskietki, taśmy, obrazy; `IsoImage` (obraz CD `.iso` / surowy `.bin`, tylko odczyt, `IOpticalImage` w `Abstractions`) |
| Muzyka | `Music.Sid`, `Ay`, `Sap`, `AdLib`, `Paula`, `Trackers`, `Contracts` | odtwarzacz muzyki (`Sap`: format SAP na 6502 + POKEY; `Paula`: formaty Amiga `.mod` i `.8svx`/`.iff` na układzie Paula) |
| Wspólne | `Emu.Abstractions`, `Emu.Runtime`, `Cbm.Hosting` | kontrakty emulacji, pętla uruchomieniowa |
| Demonstracje układów (bez WPF) | `ChipDemos` | silnik demonstracji i testery rejestrów; etap 1 (T13.04): PIT, PPI, głośnik PC, VIA, PIA; reszta rodzin w etapie 3 (`docs/import/t13-chipdemos.md`) |
| Karty PC (nowe) | `Machines.Pc.Configuration` | opis kart, zasobów i plansz x86 |
| Mapper PC (nowy) | `Machines.Pc.Mapping` | konfiguracja + płyta → `PcHardware` / `PcAtHardware` / `Pc386Hardware`, `BoardSwitches`, `PcMemoryLayout`, katalog modułu i 13 presetów podstawowych (w tym `pc386-vga`) (`PcModuleConfigurations`), kontrola startu (`PcStartCheck`: walidator + `Gaps`); zależy od `Machines.Pc` i `Pc.Configuration` (nie odwrotnie); podpięty do modułu PC (T17 B2) |
| Konfigurator (moduł UI) | `src/Modules/WpfApp4.Modules.Configurator` | strona (kafelek na stronie startowej, `nav.configurator`): płyta, gniazda, paleta kart, zworki, złącza, parametry płyty, problemy walidatora, Zastosuj (reset) i Cofnij, biblioteka profili (zapis, wczytanie, usuwanie, import i eksport jednego pliku); zna tylko `WpfApp4.Abstractions` i `Emu.Abstractions` (nie typy PC) |

## 3. Jak działa jedna maszyna

1. Moduł (np. `Modules.Vic20`) rejestruje **scoped** sesję i ViewModel.
2. `MachineInstances` tworzy kopie: tę samą maszynę można dodać wiele razy (`vic20`, `vic20-2`).
3. Kafelek na stronie startowej pojawia się, gdy ViewModel implementuje `IEmulatorRuntimeController`.
4. Sterowanie z zewnątrz idzie przez serwer MCP (`emulator_control`, `machines_control` …), a nie przez osobne ścieżki.
5. Ustawienia obrazu (`IEmulatorDisplayOptions`) każdej kopii są zapisywane w `UserSettings.MachineDisplays` pod kluczem kopii (`c64-2`), przywracane przy otwarciu i usuwane razem z kopią (`MachineInstances`).

## 4. Rozszerzenia (drukarka, sieć, joystick) — nowy mechanizm

Wcześniej każda maszyna miała własny kod przełączania urządzeń. Teraz:

- **Definicja** (`ExpansionDefinition`) = id, magistrala, nazwy, czy wymaga resetu. Jedno miejsce na rozszerzenie.
- **`ExpansionSet`** trzyma stan, robi reset gdy trzeba i zgłasza zmianę (zapis do ustawień robi się sam).
- **Katalog** (`ExpansionInfo`) jest źródłem listy dla UI i opisu narzędzi MCP.
- Stan: wdrożone na **MSX** (pilot) i **IBM PC** (`hdc`, `drive-a-write`, `drive-b-write`, `adlib`, `sb`, `parallel-covox`, `game-joystick`); reszta maszyn do migracji (plan: `declarative-extensions-design.md`).

## 5. Karty i zasoby (pod x86)

Komputery PC to płyta + sloty + karty z zasobami (porty, IRQ, DMA, pamięć). Warstwa kart:

- opisuje płyty, karty i ich zasoby (`MachineConfigurationContracts`),
- sprawdza konflikty (`ConfigurationValidator`: IRQ, porty, DMA, zajęty slot…),
- ma gotowe presety w JSON (`Pc.Configuration/Presets`, 18 szt.).

Zrobione: model, walidator, katalog PC, format plików (K1–K3). Moduł `Modules.Pc` (T11 etap 2) bierze z katalogu identyfikatory i nazwy kart (`hdc`) do `ExpansionDefinition`; karta graficzna jest częścią profilu, nie rozszerzeniem. T17 etap A (zapis i kontrakt, bez zmian w maszynach): ustawienia per kopia (`MachineSetting.Configuration`) i kontrakt `IEmulatorConfigurationController`. T17 etap B1: mapper w `Machines.Pc.Mapping` (bez UI, moduł PC jeszcze z `PcProfiles`; braki rekordów sprzętu jako lista `Gaps`, patrz `docs/import/t17-configurator.md`). T17 etap B2: moduł PC buduje maszynę z konfiguracji przez mapper (`PcEmulatorSession`: `Configuration`, `ActiveConfiguration`, `SetConfiguration`, odmowa startu z listą braków; kontroler `IEmulatorConfigurationController` w `PcViewModel`; `ConfigurationStore` w DI). Id profili PC są nowe (`pc5150-cga`, `pc5160-*`, `pc5170-*`), bez aliasów starych; zapisany stary id wraca do domyślnego z ostrzeżeniem w logu i powiadomieniem (`MachineInstances`). T17 etap C: most rozszerzeń (K5) i MCP `machine_configure` (K6). Dziewięć rozszerzeń PC (`hdc`, `adlib`, `sb`, `parallel-covox`, `game-joystick`, `com1`, `serial-mouse`, `lpt1-printer`, `cassette`) ma zakres `ExpansionScope.Configuration`: włączenie przepisuje konfigurację (`PcExpansionConfiguration` w `Machines.Pc.Mapping`: karta do pierwszego wolnego gniazda, urządzenie na złączu), a flagi sesji wynikają z konfiguracji, więc urządzenie nie wraca po restarcie. Wspólne drobne edycje (`ConfigurationEdits` w `Emu.Abstractions`: place, remove, jumper, attach, detach) używa też MCP. Narzędzie `MachineConfigureTool` + czysty `ConfigurationPayload` w `src/WpfApp4/Services/Mcp`. T17 etap D: okno projektanta (`Modules.Configurator`) używa tego samego kodu co MCP: `ConfigurationWorkflow` (`WpfApp4.Abstractions/Services`: zapis po kontroli pliku, Zastosuj, Cofnij, wczytanie presetu/pliku, zapis i usuwanie w bibliotece, teksty zgłoszeń walidatora) i `ConfigurationEdits` (w tym `SetBoard`, `SetParameter`, MCP `board` i `parameter`); kontroler maszyny `IEmulatorConfigurationController`, katalog z `controller.Catalog`. Plan: `card-resource-layer-design.md`.

## 6. Jakość

- Budowanie: 0 ostrzeżeń, 0 błędów. Testy: 37 projektów, 2315 zaliczonych, 9 pominiętych (brak ROM-ów).
- ROM-ów **nigdy** nie ma w repo (testy bez nich się pomijają).
- Każda zmiana w maszynie aktualizuje `machine-capabilities-checklist.json` i `machines-roadmap.md`.

## 7. Gdzie czego szukać

| Chcę… | Patrz |
|---|---|
| dodać maszynę | `machines-roadmap.md`, `scripts/emulation-checklist.ps1 new` |
| dodać rozszerzenie | `declarative-extensions-design.md` |
| konfiguracja kopii maszyny (zapis, plik, biblioteka profili) | `IEmulatorConfigurationController` (`EmulatorExtensionContracts.cs`); `MachineSetting.Configuration` w `UserSettings.cs` (zwarty JSON schema 2), odtwarzane i zapisywane w `MachineInstances` (po profilu, przed rozszerzeniami; nieczytelny tekst zostaje z wpisem w logu); plik: `Emu.Abstractions/Configuration/Machines/ConfigurationFile.cs` (`Read` z limitem rozmiaru przed odczytem, limity 32 karty / 64 wpisy / id 64 / ścieżka 260, bez ścieżek bezwzględnych i `..`, `ResolveBios` trzyma BIOS w `roms/`); biblioteka profili: `WpfApp4.Abstractions/Services/ConfigurationStore.cs` (`%LOCALAPPDATA%\WpfApp4\configurations`, `EmulationOptions.ConfigurationsDirectory`); plan: `docs/import/t17-configurator.md` |
| dodać kartę PC | `card-resource-layer-design.md` (moduł: `src/Modules/WpfApp4.Modules.Pc`, presety podstawowe w `Machines.Pc.Mapping/PcModuleConfigurations.cs`) |
| nośniki PC (dyskietki, XT-IDE) | `Modules.Pc/Services/PcEmulatorSession.Media.cs`, `RawHardDiskImage` (zapis z `MediaFileVersion`) |
| sterować aplikacją | `AGENTS.md` (narzędzia MCP) |
| MCP `machine_configure` (konfiguracja płyty, kart, zworek, urządzeń; biblioteka profili) | `src/WpfApp4/Services/Mcp/MachineConfigureTool.cs` (akcje, schemat z katalogów `ConfigurationCatalog` w DI), `ConfigurationPayload.cs` (karty, zasoby hex, `issues` z `ConfigIssue_*`); testy `McpServerTests`, `ConfigurationPayloadTests` |
| strona Konfigurator (moduł) | `src/Modules/WpfApp4.Modules.Configurator`: `ConfiguratorViewModel` (maszyna z listy kopii `MachineInstances`, wiersze gniazd, paleta, zworki, złącza, problemy, biblioteka), `ConfigurableMachines` (kopie z kontrolerem konfiguracji), `ConfigurationFileDialogs` (przez `FileDialogs.Show`); wspólny kod z MCP: `WpfApp4.Abstractions/Services/ConfigurationWorkflow.cs`; testy `tests/Modules/WpfApp4.Modules.Configurator.Tests`, `ConfiguratorModuleTests` |
| śledzić import x86 | narzędzia `wpfapp4-import`, `docs/import/` |
| strona demonstracji układów (moduł) | `src/Modules/WpfApp4.Modules.ChipDemos`: lista demonstracji wg grupy, uruchomienie, werdykt, parametry, test rejestrów; ustawienia w `UserSettings` (`ChipDemo*`); kontrakt `IChipDemosController` w `WpfApp4.Abstractions`; MCP `chip_demos` (`ChipDemosControlTool`); testy `tests/Modules/WpfApp4.Modules.ChipDemos.Tests` |
| terminal VT100 (parser, ekran; biblioteka bez WPF) | `src/Terminal/WpfApp4.Terminal`, testy `tests/Terminal/WpfApp4.Terminal.Tests`; plan: `docs/import/tasks/t09-vt100.md` |
| terminal VT100: połączenia (moduł `Modules.Terminal`) | loopback, TCP (zgoda), Telnet (`TelnetStream`: IAC, ECHO i SGA przyjmowane, reszta odrzucana), ConPTY (cmd, WSL), port szeregowy; każde tylko z jawnej akcji na stronie, MCP otwiera wyłącznie loopback |
| strona terminala VT100 (moduł) | `src/Modules/WpfApp4.Modules.Terminal`: ekran z czcionki DEC (`IGlyphFontSource` `dec-vt100-10x10`) rysowany przez `TextCellRenderer`; klawisze przez `ConsoleKeyboardBehavior` i `VtKeyEncoder`; połączenia (`ITerminalConnection`): pętla zwrotna, TCP, powłoka ConPTY (cmd, WSL), port szeregowy; każde otwiera tylko użytkownik na stronie; testy `tests/Modules/WpfApp4.Modules.Terminal.Tests`; MCP `terminal_control` (`TerminalControlTool`) |
