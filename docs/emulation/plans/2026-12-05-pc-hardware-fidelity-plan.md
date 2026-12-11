# Plan pełnej zgodności sprzętowej rodziny PC (zworki, konfiguracje domyślne, peryferia)

Dokument zbiera konkretne zmiany potrzebne do osiągnięcia pełnej zgodności z fizycznym sprzętem w warstwie konfiguracji (`WpfApp4.Emu.Machines.Pc.Configuration`), mapowania (`WpfApp4.Emu.Machines.Pc.Mapping`), rdzenia emulacji (`WpfApp4.Emu.Machines.Pc`, `WpfApp4.Emu.Devices.Pc`) oraz modułu `WpfApp4.Modules.Pc`.

---

## 1. Zworki kart rozszerzeń (usunięcie luki `PcMappingGaps.Jumpers`)

Obecnie [PcHardwareMapper.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Pc.Mapping/PcHardwareMapper.cs) przekazuje do sprzętu wyłącznie:
- `Hdc` (`XT-IDE`): zworka `rom` (`0xC8000`–`0xE0000`) → `XtIdeRomAddress`,
- `Ne2000` (tylko `80386`): zworki `port` (`300h`–`360h`) i `irq` (`3/9/10/11/12`) → `Pc386Hardware.Network`,
- `SoundBlaster` (tylko `AT` i `80386`): zworki `port` (`220h`/`240h`), `irq` (`2/3/5/7`), `dma` (`0/1/3`) → `SoundBlasterJumpers`.

Pozostałe zworki z [PcCards.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Pc.Configuration/PcCards.cs) są ignorowane w warstwie wykonawczej i zgłaszają lukę `jumpers`:

1. **`SoundBlaster` na płytach XT (`ibm-pc-5150`, `ibm-pc-5160`)** — **[ZAIMPLEMENTOWANO]**
   - Dodano `SoundBlasterConfig? SoundBlasterJumpers` do `PcHardware`, przekazano zworki do `PcBus` w `PcMachine` i zmapowano w `PcHardwareMapper.ToXt(...)`.
2. **`Serial` oraz `MultiIo.com.port` (XT, AT, 386)** — **[ZAIMPLEMENTOWANO dla 1. portu COM]**
   - Dodano `PcPortConfig` (`Com1Jumpers`) w `PcHardware`, `PcAtHardware`, `Pc386Hardware`, dynamiczne mapowanie adresu i IRQ w `PcBus` i `AtBus` oraz `SerialJumpers` w `PcHardwareMapper`.
   - Nadal otwarte: zwiększenie `MaxInstances` karty `Serial` z `1` do `2` dla jednoczesnego `COM1` + `COM2`.
3. **`Parallel` oraz `MultiIo.lpt.port` (XT, AT, 386)** — **[ZAIMPLEMENTOWANO]**
   - Dodano `PcPortConfig` (`Lpt1Jumpers`) w `PcHardware`, `PcAtHardware`, `Pc386Hardware`, dynamiczne mapowanie portu (w tym `Covox` na `PcBus`) i IRQ w `PcBus` i `AtBus` oraz `ParallelJumpers` w `PcHardwareMapper`.

4. **`FdcHdcAt` (`hdc-irq`)**
   - Obecnie zworka ma jedną opcję (`14`: `1F0h–1F7h`, `3F6h`, `IRQ 14`). W razie dodania kontrolera wtórnego/alternatywnego rozszerzyć opcje i mapowanie w `AtBus`.

---

## 2. Domyślna konfiguracja i profile modułu PC

Obecnie w [PcModuleConfigurations.cs](../../../src/Emulation/WpfApp4.Emu.Machines.Pc.Mapping/PcModuleConfigurations.cs) domyślny profil startowy (`DefaultId = "pc5150-cga"`) oraz pozostałe 12 profili podstawowych powstają przez `Strip(...)`, który usuwa `MultiIo` (`COM`/`LPT`/port gier), `Hdc` (`XT-IDE`), `Coprocessor`, `Cassette` i `ExactTiming`.

1. **Wyrównanie domyślnej konfiguracji z fizycznym sprzętem**
   - Zdecydować i ustawić jako domyślną pełną konfigurację odpowiadającą fizycznemu zestawowi (np. pełny preset `ibm-pc-5150` z `Presets/ibm-pc-5150.json` zamiast okrojonego `pc5150-cga`, lub zachowanie `pc5150-cga` z pełnym wyposażeniem bazowym płyty).
   - Upewnić się, że `BoardSwitches` (przełączniki DIP płyty głównej 5150/5160) oraz bajt wyposażenia CMOS (AT/386) są spójne z zamontowanymi kartami (typ karty wideo, liczba stacji dyskietek, obecność koprocesora 8087/80287/80387, rozmiar RAM).

2. **Spójność rozszerzeń `set_expansion` z Konfiguratorem**
   - Na płytach AT (`ibm-pc-5170`) część rozszerzeń (`com1`, `serial-mouse`, `lpt1-printer`, `cassette`, `parallel-covox`, `game-joystick`) pozostaje zablokowana w `set_expansion` mimo obecności pól `Com1`, `Lpt1`, `SerialMouse` w `PcAtHardware`. Należy wyrównać obsługę w `PcExpansionConfiguration.cs` i `PcEmulatorSession.cs`.

---

## 3. Karty sieciowe, napędy i magistrale między rodzinami

1. **NE2000 na płytach 286 (`ibm-pc-5170`, `ibm-ps2-30-286`)** — **[ZAIMPLEMENTOWANO]**
   - Dodano `Ne2000Config? Network` do `PcAtHardware`, przekazano do `AtBus` w `PcAtMachine.Create`, zdjęto ograniczenie `PcMappingGaps.Network` dla 80286 w `PcHardwareMapper` oraz odblokowano `HasNetwork` / `DescribeNetwork` dla `IsAt` w `PcEmulatorSession`.

2. **ATAPI CD-ROM — brakujące funkcje sprzętu**
   - Dodać obsługę trybu DMA w `AtapiCdController` (obecnie `PACKET` z bitem DMA kończy się `ABRT`), wielosesyjnych obrazów oraz ścieżek audio CD (zgodnie z [atapi-cdrom.md](../atapi-cdrom.md)).

3. **Kontroler XT (`hdc`) i napędy na płytach 286/386**
   - Sprawdzić i domknąć zachowanie bootowania z dysku twardego WD1003 (`ata0`) na `generic-pc-386` z BIOS-em Bochs oraz obsługę `hdd-folder` w spójny sposób na XT i AT/386.

---

## 4. Zgodność specyficzna dla rodzin IBM PS/2, wideo i zapisu stanu

Szczegóły ograniczeń opisane są w [machine-capabilities-checklist.json](../machine-capabilities-checklist.json) oraz [pc-ps2-mca.md](../pc-ps2-mca.md) / [pc-mcga.md](../pc-mcga.md) / [pc-vga.md](../pc-vga.md):

1. **IBM PS/2 (modele 25, 30, 30-286, 50, 60)**
   - Własne identyfikatory modelu/podmodelu (`FAh`/`FCh`) i obsługa `INT 15h` zależne od obecności oryginalnych BIOS-ów PS/2 (obecnie fallback na GLaBIOS XT / BIOS AT 5170).
   - Magistrala MCA w modelach 50 i 60: obecnie wyłącznie elementy planarne; pełna zgodność wymaga portów konfiguracji płyty (`94h`, `96h`), rejestrów POS (`100h`–`107h`) i slotów kart MCA.
   - MCGA (modele 25 i 30): domknięcie zegara kropki, ładowania czcionki w bloku i trybu monitora monochromatycznego.

2. **Karty wideo (CGA / EGA / VGA)**
   - CGA: opcjonalna korekcja proporcji 4:3 (obecnie stałe `640x400` o kwadratowych pikselach) oraz mapowanie pełnego zestawu klawiszy sterujących z hosta.
   - VGA: tryby VESA, tryb 132-kolumnowy, przerwanie pionowego powrotu oraz overscan.

3. **Zapis i wczytanie stanu (`save_state` / `quicksave`)**
   - Dodać serializację migawki dla kart **EGA, VGA, MCGA, XT-IDE, AdLib, Sound Blaster, Covox, LPT1, portu gier** oraz całych maszyn **PC/AT (80286)**, **PS/2** i **Generic PC 386** (obecnie zwracają odmowę `NotSupported`).

---

## 5. Proponowana kolejność prac i testy

1. **Krok 1 — Zworki XT/AT/386 (`SoundBlaster` XT, `Serial`, `Parallel`)**: aktualizacja `PcHardware` / `PcAtHardware` / `Pc386Hardware`, `PcBus` / `AtBus` i usunięcie wyjątków z `JumpersAreDefault`; testy jednostkowe kolizji i pracy na niestandardowych portach/IRQ.
2. **Krok 2 — Domyślna konfiguracja i rozszerzenia AT**: ustawienie pełnej konfiguracji domyślnej, weryfikacja `BoardSwitches` / CMOS oraz odblokowanie peryferiów AT w `set_expansion`.
3. **Krok 3 — `NE2000` na 286 i `ATAPI` DMA**: rozszerzenie `PcAtHardware` oraz `AtapiCdController`.
4. **Krok 4 — Zapis stanu oraz PS/2 / VGA**: migawki dla pozostałych kart/maszyn oraz dalsze domknięcie MCGA/MCA.
5. Po każdym kroku: aktualizacja `machine-capabilities-checklist.json` (`scripts/emulation-checklist.ps1 validate`), pełny build (`0` ostrzeżeń) oraz weryfikacja w uruchomionej aplikacji przez `wpfapp4-runtime`.
