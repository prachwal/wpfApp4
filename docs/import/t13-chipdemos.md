# T13 · Demonstracje układów: rozpoznanie i zakres

Status: rozpoznanie (T13.01–T13.03). Bez przenoszenia kodu. Źródło: `..\wpf-app` (tylko odczyt).
Zadanie: [tasks/t13-chip-demos.md](tasks/t13-chip-demos.md).

---

## 1. Co to jest i jak działa

**Demonstracja układu** to mały program, który sprawdza jeden układ scalony (np. timer 8253, PIA 6820, SID) albo pokazuje jego działanie. Każda demonstracja:

- ma **identyfikator** (np. `pit8253.modes`), **grupę** (np. „IBM PC”), **tytuł** i **zegar**;
- ma **scenariusze** albo **parametry** (np. tryb grafiki, głośność);
- po uruchomieniu daje **werdykt**: lista sprawdzeń (przeszło / nie przeszło) i wartości;
- w zależności od możliwości jest **graficzna** (`Frame`), **dźwiękowa** (`Audio`) albo **scenariuszowa** (reszta). Rodzinę wylicza klasa bazowa `ChipDemo` z pola `Capabilities`.

**Rejestracja.** Wszystkie demonstracje są w jednym miejscu: `ChipDemoCatalog.Factories` (plik `ChipDemoCatalog.cs`). Aplikacja i testy zbiorcze biorą listę stąd. Ta lista ma **71 pozycji** liczonych z katalogu:

- 44 ręcznie napisane demonstracje (`Demos/`),
- 19 testerów rejestrów (jeden na każdy wpis w `ChipCatalog.All`),
- 8 podglądów obrazka (jeden na każdy układ w `PictureModeCatalog`).

(Starsze dokumenty wpf-app mówią o 67 demach; to liczba sprzed ostatnich zmian.)

**Silnik** (`WpfApp.Emu.ChipDemos`, ok. 9 000–10 000 linii) to kod bez WPF: klasa `ChipDemo`, `ChipDemoRunner`, narzędzia testowe (`ChipHarness`, `ChipBus`, `RegisterMap`, `EventRecorder`), analiza dźwięku (`AudioAnalysis`, `WavFile`) i podglądy obrazka (`Picture/`, w tym kwantyzacja kolorów `Quantizer`).

**Interfejs** (`WpfApp.Module.ChipDemos`, ok. 1 100 linii C# + XAML) to zakładka „Demo układów” w oknie głównego programu:

- `ChipDemosTabViewModel` (635 linii) — lista demonstracji, uruchamianie, wyniki, odtwarzanie dźwięku (przez `WaveOutSink`), sterowanie padem;
- `ChipDemoItemViewModel`, `ChipDemoSettings`, `PictureFileLoader`, `DemoLedBrushConverter`;
- widoki XAML: `ChipDemosTabView`, `DemoControlBar`, `DemoDetailPanel`, `DemoParameterRow`, `DemoResultSection`, `DemoScenarioBar`, `TabTemplates.xaml`;
- `ChipDemosModule` rejestruje zakładkę w DI.

**Zapis ustawień.** Ustawienia zakładki są w pliku `chip-demos.json`. Domyślna ścieżka to `%LOCALAPPDATA%\WpfApp\chip-demos.json` (`ChipDemoSettings.DefaultPath`). Można ją zmienić w konfiguracji `AppSettings:ChipDemos:SettingsPath`. Plik nie był czytany ani zmieniany w tym rozpoznaniu.

---

## 2. Tabela demonstracji

Liczby linii podane dla pliku źródłowego. Kolumna „wpfApp4” pokazuje odpowiednik w tym repozytorium. „Drift” oznacza, że plik o tej samej nazwie w wpfApp4 **różni się** od wersji w wpf-app (wynik `import_drift`); takich plików nie nadpisujemy.

Skróty w kolumnie „Zależy od (wpf-app)”: `Pc` = `Devices.Pc`, `C64` = `Devices.Cia6526`/`Sid`/`VicII` itd., `Audio` = `Devices.Audio`, `Pet` = `Machines.Pet`.

### 2.1 Wspólne i ogólne

| Plik (wpf-app) | Układ / rodzina | Linie | Zależy od (wpf-app) | Odpowiednik w wpfApp4 | Test w źródle |
| :--- | :--- | ---: | :--- | :--- | :--- |
| `Demos/HelloToneDemo.cs` (`hello.tone`) | Generator tonu, test audio | 73 | Audio, Abstractions, Analysis | Brak typu „demo”; audio: `ChipAudio`, `Devices.Ay/Audio/PcmRing` | Tak (`HelloToneDemoTests`) |
| `Demos/RegisterTesterDemo.cs` (19 wpisów) | Test rejestrów każdego układu z katalogu | 114 | `ChipCatalog` (Devices: Cia, Pia, Via, Vic, Sid, Pit, Ppi, Pic, Dma, Uart, Crtc, Fdc, Ay, Z80 PIO/SIO, WD1793, XT-IDE, POST) | Odpowiedniki: patrz §3 | Tak, zbiorczo (`ChipDemoFamilyTests`) |
| `Tools/*.cs` (ChipBus, ChipHarness, EventRecorder, RegisterMap, Pc8088Rig, Pc8088Observer) | Narzędzia testowe | 22–130 każdy | Abstractions, Devices | Brak; do napisania | Tak (`ChipDemoToolsTests`, `Pc8088RigTests`) |
| `ChipDemo.cs`, `ChipDemoCatalog.cs`, `ChipDemoRunner.cs`, `Tools/ChipCatalog.cs` | Klasa bazowa, rejestr, uruchamianie | 188 / 33 / 107 / 61 | Abstractions | Brak; do napisania | Tak (zbiorczo) |
| `Analysis/AudioAnalysis.cs`, `Analysis/WavFile.cs` | Analiza dźwięku, zapis WAV | 78 / 35 | — | Brak | Tak (`AudioToolsTests`) |

### 2.2 Demonstracje (35 plików w `Demos/`)

| Plik | Układ / rodzina | Linie | Zależy od (wpf-app) | Odpowiednik w wpfApp4 | Test w źródle |
| :--- | :--- | ---: | :--- | :--- | :--- |
| `Pit8253ModesDemo.cs` | PIT 8253, tryby liczników (IBM PC) | 281 | Pc | `Devices.Pc/Pit8253.cs` (**drift**) | Tak |
| `PcSpeakerDemo.cs` | PIT + PPI, głośnik PC | 126 | Abstractions, Audio, Pc | `Devices.Pc/PcSpeaker.cs` (bez driftu) | Tak |
| `Ppi8255PortsDemo.cs` | PPI 8255, tryb 0 i BSR | 177 | Pc | `Devices.Pc/Ppi8255.cs` (**drift**) | Tak |
| `Pic8259IrqChainDemo.cs` | PIC 8259, priorytety i EOI | 400 | Pc | `Devices.Pc/Pic8259.cs` (**drift**) | Tak |
| `PicCascadeDemo.cs` | PIC 8259, kaskada AT | 240 | Pc | `Devices.Pc/Pic8259.cs` (**drift**) | Tak |
| `Dma8237Demo.cs` | DMA 8237, kanały i transfery | 276 | Pc | `Devices.Pc/Dma8237.cs` (**drift**) | Tak |
| `Dma16BitDemo.cs` | DMA 8237, tryb 16-bit (AT) | 134 | Pc | `Devices.Pc/Dma8237.cs` (**drift**) | Tak |
| `Uart8250Demo.cs` | UART 8250, pętla i przerwania | 251 | Pc | `Devices.Pc/Uart8250.cs` (**drift**) | Tak |
| `Kbc8042Demo.cs` | Kontroler klawiatury 8042 (AT) | 269 | Pc, Tools | `Devices.Pc/Kbc8042.cs` (**drift**) | Tak |
| `Cmos146818Demo.cs` | MC146818, CMOS i RTC | 139 | Pc | `Devices.Pc/Cmos146818.cs` (**drift**) | Tak |
| `SoundBlasterDemo.cs` | Sound Blaster, DSP/DMA/IRQ | 298 | Pc, Audio, Analysis | `Devices.Pc/SoundBlaster.cs` (bez driftu) | Tak |
| `CovoxDemo.cs` | Covox DAC na LPT | 238 | Pc, Audio, Analysis | `Devices.Pc/Covox.cs` (bez driftu) | Tak |
| `AdLibOpl2Demo.cs` | OPL2 (AdLib) | 281 | Audio, Pc, Analysis | `Music.AdLib/AdLibOpl2.cs` (inny moduł, poza Devices) | Tak |
| `Fdc765Demo.cs` | NEC 765, komendy, fazy, DMA | 421 | Fdc, Pc | `Devices.C64/Fdc/Fdc765.cs` (**drift**), `Upd765.cs` | Tak |
| `Crtc6545Demo.cs` | CRTC 6545 | 200 | Crtc | `Devices.C64/Crtc/Crtc6545.cs` (**drift**) | Tak |
| `Via6522TimersDemo.cs` | VIA 6522, T1/T2/PB7 (wspólne 65xx) | 200 | Via6522 | `Devices.C64/Via6522/Via6522.cs` (**drift**) | Tak |
| `Via6522ShiftHandshakeDemo.cs` | VIA 6522, rejestr przesuwny | 203 | Via6522 | jw. (**drift**) | Tak |
| `Pia6820ControlLinesDemo.cs` | PIA 6820, linie CA/CB, IRQ | 160 | Pia6820, Tools | `Devices.C64/Pia/Pia6820.cs` (**drift**) | Tak |
| `Pia6820LinkDemo.cs` | Dwa PIA, przesyłanie bajtów | 141 | Pia6820, Tools | jw. (**drift**) | Tak |
| `Cia6526Demos.cs` (4 demo: timery, TOD, szeregowe, joystick) | CIA 6526 (Commodore) | 320 | Cia6526, Abstractions | `Devices.C64/Cia6526/Cia6526.cs` (**drift**) | Tak (`Cia6526DemoTests`) |
| `VicIIDemos.cs` (3 demo: raster, duszki, tryby) | VIC-II (C64) | 382 | VicII, Abstractions | `Devices.C64/VicII/VicII.cs` (bez driftu) | Tak (`VicIIDemoTests`) |
| `SidVoicesDemo.cs` | SID, trzy głosy i obwiednia | 178 | Sid, Audio, Analysis | `Devices.C64/Sid/Mos6581Sid.cs` (**drift**) | Tak |
| `SidAdvancedDemos.cs` (3 demo: filtr, digi, pots) | SID, filtr/sample/pady | 205 | Sid, Audio, Analysis | jw. (**drift**) | Tak |
| `AyDemos.cs` (3 demo + helper) | AY-3-8910 / YM2149 | 240 | Ay, Audio, Analysis | `Devices.Ay/Ay38910.cs` (**drift**), `Ay/Audio/PcmRing.cs` (**drift**) | Tak (`AyDemoTests`) |
| `Cpu6809AluDemo.cs` | CPU 6809, ALU 16-bit | 81 | Cpu.M6809 | `Cpu.M6809` (1 plik w driftcie) | Tak |
| `Acia6551Demo.cs` | ACIA 6551 (SuperPET), RS-232 | 165 | Machines.Serial, Machines.C64.Cycle, Machines.Pet | `Machines.C64/Serial/Mos6551.cs` (w maszynie, nie w Devices) | Tak |
| `AtariAnticDemo.cs` | ANTIC (Atari 800), tryby obrazu | 156 | Chips.Atari | `Machines.Atari800/Chips/AtariAntic.cs` (drift w katalogu Atari) | Brak bezpośredniego testu |
| `AtariChipDemo.cs` (`gtia`, `pokey`) | GTIA i POKEY, test podstawowy | 153 | Chips.Atari, Audio | `Machines.Atari800/Chips/AtariGtia.cs`, `Devices.Pokey/AtariPokey.cs` (drift) | Tak (`AtariChipDemoTests`) |
| `AtariPokeyAudioDemo.cs` | POKEY, cztery kanały dźwięku | 90 | Chips.Atari | `Devices.Pokey/AtariPokey.cs` (drift) | Brak bezpośredniego testu |
| `PetKeyboardPiaDemo.cs` | PET, skan klawiatury i 50 Hz na PIA1 | 349 | Pia6820, Cpu.Mos6502, Machines.Pet | Pia6820 (drift) + `Machines.Pet` | Tak |
| `PetIeee488Demo.cs` | PET, IEEE-488, SAVE/LOAD/katalog | 318 | Machines.Pet.Ieee, CbmDos | `Machines.Pet` i `Devices.C64/CbmIec` (częściowo) | Tak |
| `PetCrtc80Demo.cs` | PET 8032, CRTC 80 kolumn | 178 | Crtc, Pet | `Crtc6545` (drift) + `Machines.Pet` | Tak |
| `PetUserPortViaDemo.cs` | PET, port użytkownika VIA | 95 | Via6522, Pet | `Via6522` (drift) + `Machines.Pet` | Tak |

### 2.3 Podglądy obrazka (`Picture/`)

| Plik | Układ / tryby | Linie | Zależy od (wpf-app) | Odpowiednik w wpfApp4 | Test w źródle |
| :--- | :--- | ---: | :--- | :--- | :--- |
| `PicturePreviewDemo.cs`, `PictureImage.cs`, `PictureLibrary.cs`, `PictureMode.cs`, `PictureModeCatalog.cs` | Wspólne ramy podglądu | 111 / 114 / 24 / 57 / 25 | Abstractions | Brak; do napisania | Tak (`PicturePreview*Tests`, 5 plików) |
| `Quantizer.cs` | Kwantyzacja kolorów | 262 | — | Brak | Tak (zbiorczo) |
| `Modes/Tms9918PictureModes.cs` (2 tryby) | TMS9918A (MSX) | 116 | — | `Machines.Msx/Tms9918/Tms9918a.cs` | Tak |
| `Modes/CgaPictureModes.cs` (5 trybów) | CGA (IBM PC) | 83 | — | **Nie znaleziono klasy CGA** | Tak |
| `Modes/EgaPictureModes.cs` (3 tryby) | EGA (IBM PC) | 147 | — | `Machines.Pc/EgaAdapter.cs` | Tak |
| `Modes/VgaPictureModes.cs` (2 tryby) | VGA (IBM PC) | 159 | — | `Machines.Pc/VgaAdapter.cs` | Tak |
| `Modes/McgaPictureModes.cs` (3 tryby) | MCGA (PS/2) | 128 | — | **Nie znaleziono klasy MCGA** | Tak |
| `Modes/VicIIPictureModes.cs` (2 tryby) | VIC-II (C64) | 140 | — | `Devices.C64/VicII/VicII.cs` | Tak |
| `Modes/TedPictureModes.cs` (2 tryby) | TED 7360 (Plus/4) | 139 | — | `Machines.Plus4/Ted7360.cs` | Tak |
| `Modes/CpcPictureModes.cs` (3 tryby) | Gate Array (CPC) | 92 | — | `Machines.Cpc/CpcGateArray.cs` | Tak |

### 2.4 Interfejs (`src/Features/WpfApp.Module.ChipDemos`) i testy

| Plik | Rola | Linie | Uwagi |
| :--- | :--- | ---: | :--- |
| `ChipDemosTabViewModel.cs` | Główny ViewModel zakładki | 635 | Zależy od WPF (`System.Windows`, obrazy, dźwięk WaveOut) |
| `ChipDemoItemViewModel.cs` | Wiersz listy demo | 124 | |
| `ChipDemoSettings.cs` | Ustawienia i ścieżka `chip-demos.json` | 65 | |
| `ChipDemosModule.cs` | Rejestracja w DI (`ITabModule`) | 40 | Wzorzec do przepisania na `src/Modules/WpfApp4.Modules.*` |
| `PictureFileLoader.cs`, `DemoLedBrushConverter.cs` | Ładowanie obrazka, kolor LED | 31 / 31 | WPF |
| XAML (`ChipDemosTabView`, `DemoControlBar`, `DemoDetailPanel`, `DemoParameterRow`, `DemoResultSection`, `DemoScenarioBar`, `TabTemplates`) | Widoki | 8–9 linii code-behind każdy | Code-behind bez logiki, zgodnie z zasadami |
| `test/Application/WpfApp.Tests/ViewModels/ChipDemosTabViewModelTests.cs` | Testy ViewModelu | 841 | Największy test; do przepisania |
| `test/Application/WpfApp.Tests/Services/JsonChipDemoSettingsStoreTests.cs` | Testy zapisu ustawień | 61 | |
| `test/Emulation/WpfApp.Emu.Tests/ChipDemos/*.cs` (ok. 50 plików) | Testy demonstracji i narzędzi | 17–225 każdy | Osobny projekt testów w źródle |

---

## 3. Odpowiedniki w wpfApp4 (co już jest)

Układy, które **są** w wpfApp4 (nazwa typu i plik):

| Układ | Typ w wpfApp4 | Miejsce |
| :--- | :--- | :--- |
| PIT 8253 | `Pit8253` | `WpfApp4.Emu.Devices.Pc/Pit8253.cs` |
| PPI 8255 | `Ppi8255` | `WpfApp4.Emu.Devices.Pc/Ppi8255.cs` |
| PIC 8259 | `Pic8259` | `WpfApp4.Emu.Devices.Pc/Pic8259.cs` |
| DMA 8237 | `Dma8237` | `WpfApp4.Emu.Devices.Pc/Dma8237.cs` |
| UART 8250 | `Uart8250` | `WpfApp4.Emu.Devices.Pc/Uart8250.cs` |
| KBC 8042 | `Kbc8042` | `WpfApp4.Emu.Devices.Pc/Kbc8042.cs` |
| CMOS/RTC | `Cmos146818` | `WpfApp4.Emu.Devices.Pc/Cmos146818.cs` |
| Port równoległy / POST | `ParallelPort`, `PostCodePort` | `WpfApp4.Emu.Devices.Pc/` |
| Głośnik PC, Covox, Sound Blaster | `PcSpeaker`, `Covox`, `SoundBlaster` | `WpfApp4.Emu.Devices.Pc/` |
| NEC 765 / UPD765 | `Fdc765`, `Upd765` | `WpfApp4.Emu.Devices.Nec/Fdc/` |
| WD1793 | `Wd1793` | `WpfApp4.Emu.Devices.WesternDigital/Fdc/` |
| CRTC 6545 | `Crtc6545` | `WpfApp4.Emu.Devices.MosTechnology/Crtc/` |
| PIA 6820 | `Pia6820` | `WpfApp4.Emu.Devices.Motorola/Pia/` |
| VIA 6522 | `Via6522` | `WpfApp4.Emu.Devices.MosTechnology/Via6522/` |
| CIA 6526 | `Cia6526` | `WpfApp4.Emu.Devices.MosTechnology/Cia/` |
| VIC-II | `VicII` | `WpfApp4.Emu.Devices.Commodore/VicII/` |
| SID 6581 | `Mos6581Sid` | `WpfApp4.Emu.Devices.MosTechnology/Sid/` |
| AY-3-8910 | `Ay38910` | `WpfApp4.Emu.Devices.Ay/` |
| OPL2 (AdLib) | `AdLibOpl2` | `WpfApp4.Emu.Music.AdLib/` (moduł muzyczny) |
| POKEY | `AtariPokey` | `WpfApp4.Emu.Devices.Pokey/` |
| ANTIC, GTIA | `AtariAntic`, `AtariGtia` | `WpfApp4.Emu.Machines.Atari800/Chips/` (w maszynie) |
| ACIA 6551 | `Mos6551` | `WpfApp4.Emu.Machines.C64/Serial/` (w maszynie) |
| Z80 PIO / SIO | `Z80Pio`, `Z80Sio` | `WpfApp4.Emu.Machines.Kaypro/Devices/` (w maszynie) |
| XT-IDE | `XtIdeController` | `WpfApp4.Emu.Machines.Pc/` (w maszynie) |
| TMS9918 | `Tms9918a` | `WpfApp4.Emu.Machines.Msx/Tms9918/` (w maszynie) |
| TED 7360 | `Ted7360` | `WpfApp4.Emu.Machines.Plus4/` (w maszynie) |
| EGA / VGA | `EgaAdapter`, `VgaAdapter` | `WpfApp4.Emu.Machines.Pc/` (w maszynie) |
| CPC Gate Array | `CpcGateArray` | `WpfApp4.Emu.Machines.Cpc/` (w maszynie) |
| CPU 6502 / 6809 / 8080 / Z80 / 8086 / 80286 | `Cpu6502`, `Cpu6809`, `Cpu8080`, `CpuZ80`, `Cpu8086`, `Cpu80286` | `WpfApp4.Emu.Cpu.*` |
| Kaseta, CBM IEC | `CassetteDeck`, `CbmIecBus` | `WpfApp4.Emu.Devices.Commodore/Cassette/`, `CbmIec/` |

**Brak w wpfApp4 (jako typ):** CGA, MCGA (klas nie znaleziono; EGA/VGA mogą je częściowo obejmować — do sprawdzenia), VIC-I (nie ma w ChipDemos ani w wpfApp4 jako demo).

**Różnice w API (ważne dla T13.12 i etapu 1).** Pliki o tej samej nazwie w obu projektach **różnią się**: `import_drift` pokazuje 9 różnych plików w `Devices.Pc` (w tym Pit8253, Ppi8255, Pic8259, Dma8237, Uart8250, Kbc8042, Cmos146818), 17 w `Devices.C64` (w tym Cia6526, Pia6820, Via6522, Mos6581Sid, Crtc6545, Fdc765, Wd1793; VicII bez driftu), 2 w `Devices.Ay` (Ay38910, PcmRing), 1 w `Devices.Pokey` (AtariPokey) i 9 w `Machines.Atari800`. Nie wiemy jeszcze, czy różnią się nazwy metod, czy tylko zachowanie; to trzeba sprawdzić przy każdej rodzinie. Kod demonstracji nie może zostać skopiowany „jak jest”: trzeba go dopasować do API z wpfApp4 i nie nadpisywać plików wpfApp4.

---

## 4. Czego NIE przenosimy i dlaczego

| Co | Dlaczego |
| :--- | :--- |
| Demonstracje ANTIC/GTIA/POKEY jako kopia `Chips.Atari` z wpf-app | Chipy Atari są w wpfApp4 w innym miejscu i z innym API (T13.12). Rodzina ma bazować na `Machines.Atari800` i `Devices.Pokey` z wpfApp4. |
| Demonstracje PET (`PetKeyboardPia`, `PetIeee488`, `PetCrtc80`, `PetUserPortVia`) jako osobna rodzina | Zależą od maszyny PET, którą trzeba najpierw mieć w wpfApp4 (T07). Do czasu T07 zostają poza zakresem. |
| Acia6551 (SuperPET) | Zależy od SuperPET (T08, zablokowane prawami do ROM). |
| Demonstracje Z80 PIO/SIO, XT-IDE w rejestrach | Są w wpfApp4, ale w maszynach (Kaypro, PC). Do przeniesienia po wydzieleniu z maszyn. |
| CGA i MCGA w podglądzie obrazka | Nie znaleziono ich klas w wpfApp4. Dopiero po zrobieniu tych układów. |
| Pliki z `bin/` i `obj/` (kopie DLL w wpf-app) | Artefakty, nie kod. |
| Test `TestFrameDemo`, `ScenarioTestDemo`, `ActionTestDemo`, `StuckDemo`, `KeysScenarioDemo` w testach | Testowe atrapy z projektu testów, nie demonstracje użytkownika. |
| Zapis `chip-demos.json` bez zmian | Nie kopiujemy pliku z użytkownika. Nowy zapis przez ustawienia wpfApp4 (patrz pytanie 5). |
| Nadpisanie plików z driftu | Zakaz z zadania T13.02 i z AGENTS.md. |

---

## 5. Propozycja zakresu pierwszej wersji (3 etapy)

Szacunek: **małe** (1–2 dni), **średnie** (3–6 dni), **duże** (ponad tydzień). Szacunki są wstępne.

### Etap 1: silnik biblioteki i rodziny o najmniejszym ryzyku

Projekt: nowy `src/Emulation/WpfApp4.Emu.ChipDemos` (bez WPF, zależy tylko od `WpfApp4.Emu.*` i `WpfApp4.Abstractions`).

- Silnik: `ChipDemo`, `ChipDemoCatalog`, `ChipDemoRunner`, narzędzia (`ChipHarness`, `ChipBus`, `RegisterMap`, `EventRecorder`), analiza dźwięku (`AudioAnalysis`, `WavFile`). Szacunek: **średnie**.
- Rodzina IBM PC — timery i porty: `Pit8253ModesDemo`, `PcSpeakerDemo`, `Ppi8255PortsDemo`. Szacunek: **średnie** (drift w `Devices.Pc`).
- Rodzina wspólnych 65xx: `Via6522TimersDemo`, `Pia6820ControlLinesDemo`. Szacunek: **średnie** (drift w `Devices.C64`).
- Test rejestrów (`RegisterTesterDemo`) dla tych układów. Szacunek: **małe**.
- Test: przeniesione testy odpowiadających demonstracji, `import_verify` zielone (bramka T13.05). Szacunek: **średnie**.

### Etap 2: moduł UI i kontrakt MCP

- Moduł w `src/Modules/WpfApp4.Modules.ChipDemos` (MVVM, `[ObservableProperty]`, `[RelayCommand]`, `DynamicResource`), napisy w `Strings.resx` i `Strings.pl.resx`, rejestracja przez `App:Modules`. Szacunek: **duże** (ViewModel ma 635 linii w wpf-app).
- Kontrakt MCP w `WpfApp4.Abstractions` (lista demonstracji, uruchomienie, werdykt, parametry). Szacunek: **średnie**.
- Zapis ustawień przez `IUserSettingsService`. Szacunek: **małe**.
- Testy ViewModelu (wzorzec: `ChipDemosTabViewModelTests`). Szacunek: **średnie**.

### Etap 3: pozostałe rodziny

- Rodzina IBM PC: DMA, PIC, UART, KBC, CMOS, FDC, CRTC, Covox, Sound Blaster, PC speaker. Szacunek: **duże** (wiele driftów).
- Rodzina C64/6502: CIA (4 demo), VIC-II (3), SID (7), CPU 6809. Szacunek: **duże**.
- Rodzina AY i OPL2 (AY 3 demo, AdLib). Szacunek: **średnie**.
- Rodzina Atari (T13.12): ANTIC, GTIA, POKEY, POKEY audio, oparte na `Machines.Atari800` z wpfApp4. Szacunek: **duże**.
- Podglądy obrazka: EGA, VGA, VIC-II, TED, CPC, TMS9918. CGA i MCGA dopiero po ich zrobieniu. Szacunek: **duże**.
- Rodziny PET i Acia: po T07/T08. Poza tym zakresem.

Kolejność etapu 3 wg ryzyka: IBM PC prostsze → AY/OPL2 → C64 → Atari → obrazki.

---

## 6. Otwarte pytania do właściciela

1. **Gdzie leży silnik?** Domyślnie: nowy projekt `src/Emulation/WpfApp4.Emu.ChipDemos` (bez WPF). Alternatywa: folder w istniejącym projekcie.
2. **Czy etap 1 obejmuje Via/Pia oprócz PC?** Domyślnie: tak, tylko timery/porty PC plus Via/Pia 65xx (oba mają drift, więc to test zgodności API).
3. **Czy rodzina Atari ma używać wyłącznie chipów z `Machines.Atari800`?** Domyślnie: tak (T13.12). Jeśli nie, trzeba osobnej warstwy chipów w `Devices`.
4. **Czy CGA i MCGA mają być w pierwszej wersji?** Domyślnie: nie. Najpierw układy, potem podglądy.
5. **Gdzie zapisywać ustawienia zakładki?** Domyślnie: przez `IUserSettingsService` wpfApp4, bez kopiowania `chip-demos.json` z `%LOCALAPPDATA%\WpfApp`.

---

## 7. Co sprawdzono i czego nie

- Przeczytano listy plików, nagłówki klas, identyfikatory demonstracji (`Id`, `Group`, `Title`), `ChipDemoCatalog`, `ChipCatalog`, `PictureModeCatalog`, `ChipDemosModule`, `ChipDemoSettings` (tylko ścieżka domyślna).
- Sprawdzono, które typy istnieją w `src/Emulation/WpfApp4.Emu.*` (szukanie po nazwie klasy).
- Przeczytano `import_task T13` i `import_drift` (tylko odczyt). Nic nie nadpisano.
- Przeczytano dokumenty wpf-app `docs/ui/chip-demos-plan.md` i `docs/ui/chip-demos-redesign.md` (nagłówki). Zgodnie z nimi rodzina demonstracji wynika z `Capabilities`; plan opisuje 67 dem i starszą strukturę katalogów.
- Nie uruchamiano testów wpf-app ani nie kompilowano niczego. Liczba 71 demonstracji jest policzona ręcznie z katalogu, nie z uruchomienia.
- Nie sprawdzono szczegółowo każdej różnicy w driftach (tylko nazwy plików). Różnice w API trzeba sprawdzić w T13.12 i przy każdej rodzinie.
- Nie zaznaczano checklisty w `tasks/t13-chip-demos.md`; to zrobi właściciel albo osobny krok.

## Decyzje właściciela (2026-12-03)

1. Zakres: etapy 1-3 wg propozycji.
2. Silnik: nowy projekt `src/Emulation/WpfApp4.Emu.ChipDemos` bez WPF; ustawienia przez `IUserSettingsService` (bez kopiowania `chip-demos.json`).
3. Karty CGA i MCGA: tak, dodać także dla demonstracji (więc w etapie 3 przenosimy brakujące karty).
4. Atari tylko na układach z wpfApp4 (zgodnie z propozycją); układy 65xx obok timerów PC w etapie 1 (zgodnie z propozycją).

---

## 8. Status etapu 1 (T13.04)

- Projekt: `src/Emulation/WpfApp4.Emu.ChipDemos` (bez WPF, namespace `WpfApp4.Emu.ChipDemos`), testy: `tests/Emulation/WpfApp4.Emu.ChipDemos.Tests`. Oba w `WpfApp4.slnx`.
- Przeniesiono: `ChipDemo`, `ChipDemoCatalog` (5 dem + testery rejestrów tylko dla PIT 8253, PPI 8255, VIA 6522, PIA 6820), `ChipDemoRunner`, `Tools` (`ChipBus`, `ChipHarness`, `ChipCatalog` ograniczony do 4 układów, `EventRecorder`, `RegisterMap`), `Analysis` (`AudioAnalysis`, `WavFile`), demonstracje `Pit8253ModesDemo`, `PcSpeakerDemo`, `Ppi8255PortsDemo`, `Via6522TimersDemo`, `Pia6820ControlLinesDemo`, `RegisterTesterDemo`.
- Nie przeniesiono w etapie 1: `HelloToneDemo`, `Picture/` (podglądy), `Pc8088Rig`/`Pc8088Observer`, pozostałe demonstracje (etap 3).
- Różnice względem wpf-app: tylko przestrzenie nazw (`WpfApp.Emu.*` → `WpfApp4.Emu.*`; `Devices.Pia6820` → `Devices.Pia` zgodnie z wpfApp4). Sygnatury używanych metod `Pit8253`, `Ppi8255`, `PcSpeaker`, `Via6522`, `Pia6820`, `PcmRing` zgodne z wpfApp4 (kompilacja bez poprawek API). Drift plików tych układów nie wpływa na demonstracje etapu 1, ale testy zgodności T13.05 (`import_verify`) jeszcze nie były uruchomione.
- Testy: 51 zaliczonych, 0 niezaliczonych, 18 pominiętych z powodem w `Skip`: testy zależne od demonstracji etapu 3 (`Pic8259IrqChainDemo`, `Via6522ShiftHandshakeDemo`, `Pia6820LinkDemo`, `SidVoicesDemo`, `Crtc6545Demo`, `PetCrtc80Demo`, `Acia6551Demo`, `Cpu6809AluDemo`, `AyEnvelopesDemo`) oraz testy rodziny na pełnym katalogu (liczby grafik i dźwięku). Asercje nie zostały osłabione.
- Zasada perf: markery `perf-reviewed 2026-12-03` na `ChipHarness.Run`, `SampleProbes` i `ChipDemo.EmitSample` (kod przeniesiony bez zmian w pętli; bez pomiaru).
- Nie zrobione w tym kroku: bramka `import_verify` (T13.05), moduł UI (T13.06), kontrakt MCP (T13.07). Checklista w `tasks/t13-chip-demos.md` nie była zmieniana.
- Odstępstwa kodu od wpf-app (poza przestrzeniami nazw): `ChipCatalog` i `ChipDemoCatalog` ograniczone do etapu 1; w `ChipDemo` `ValuesFor` zwraca `Dictionary` i `ScenarioId` bez `FirstOrDefault` (poprawki analizatorów CA1859/CA1826, bez zmiany zachowania).

---

## 9. Status etapu 3a (T13.13): rodzina IBM PC

Zakres: demonstracje z rodziny IBM PC, których typ jest w wpfApp4. Silnik nadal bez WPF; moduł UI i MCP nie wymagały zmian (listę buduje `ChipDemoCatalog.CreateAll()`).

**Przeniesiono (demonstracja, id, testy):**

| Demonstracja | Id | Testy (`tests/Emulation/WpfApp4.Emu.ChipDemos.Tests`) |
| :--- | :--- | :--- |
| `Pic8259IrqChainDemo` (PIC, łańcuch IRQ, EOI, OCW3) | `pic8259.irq-chain` | `Pic8259DemoTests` (6 testów, odskoczone ze stubów) |
| `PicCascadeDemo` (dwa 8259, kaskada AT) | `pic.cascade` | `PicCascadeDemoTests` |
| `Dma8237Demo` (kanały, TC, auto-init, maski) | `dma8237.transfers` | `Dma8237DemoTests` |
| `Dma16BitDemo` (DMA 16-bit AT, kanał 5) | `dma.16bit` | `Dma16BitDemoTests` |
| `Uart8250Demo` (pętla, DLAB, IIR, modem) | `uart8250.loopback` | `Uart8250DemoTests` |
| `Kbc8042Demo` (8042, set 2 → set 1, BAT, LED) | `kbc.8042` | `Kbc8042DemoTests` |
| `Cmos146818Demo` (zegar BCD, IRQ8, suma kontrolna) | `cmos.mc146818` | `Cmos146818DemoTests` |
| `Fdc765Demo` (komendy NEC 765, DMA 2, IRQ6) | `fdc765.commands` | `Fdc765DemoTests` |
| `Crtc6545Demo` (synchronizacja, kursor, start) | `crtc6545.timing` | `ChipDemoScenarioLiveTests` (odskoczony test CRTC) |
| `CovoxDemo` (DAC na 378h) | `covox.dac` | `CovoxDemoTests` |
| `SoundBlasterDemo` (DSP, DMA, IRQ) | `sb.dsp-dma` | `SoundBlasterDemoTests` |

Narzędzia: `Tools/Pc8088Rig` i `Tools/Pc8088Observer` (procesor 8088 z `Cpu8086`), test `Pc8088RigTests`.

Testery rejestrów (`RegisterTesterDemo`) dla PIC, DMA, UART, KBC, CMOS, FDC, CRTC, Covox i Sound Blaster: 9 nowych wpisów w `ChipCatalog` (razem 13 testerów). Istniejące demonstracje etapu 1 bez zmian.

Test `ChipDemoFamilyTests.Family_ShouldFollowCapabilities` przywrócony. Sprawdza regułę rodziny (Frame → graficzne, Audio → dźwiękowe, reszta → scenariuszowe), a nie liczby, bo katalog rośnie etapami.

**Pominięto w tym etapie:**

- `WD1793` (WD1793 w wpfApp4 jest, ale w wpf-app nie ma dla niego demonstracji): nie ma czego przenosić.
- Podglądy obrazu CGA, MCGA (poza zakresem etapu 3a; w decyzjach właściciela są w etapie 3, osobno).
- Rodziny C64/6502, Atari, AY/OPL2, PET i Acia: osobne etapy (T13.11, T13.12, pozostałe).
- Testy Skip pozostające w `tests/Emulation/WpfApp4.Emu.ChipDemos.Tests` (10) dotyczą innych rodzin: `Pia6820LinkDemo` (2), `Via6522ShiftHandshakeDemo` (3), `SidVoicesDemo` (1), `PetCrtc80Demo`, `Acia6551Demo`, `Cpu6809AluDemo`, `AyEnvelopesDemo` (po 1). Asercje nie zostały osłabione.

**Różnice API i odstępstwa od wpf-app:**

- `Uart8250`: wpfApp4 modeluje ramki w taktach. `Receive` zastąpiono przez `TrySendToComputer` + `Advance`, `Transmitted` przez `FarReceived`, `ModemInputs` przez `SetDeviceLines`. Sprawdzenia po wysłaniu przesuwają zegar o dwie ramki (`Settle`). Drugi koniec kabla ustawiony na 9600 bps (`FarSettings`), bo domyślne 2400 bps nie pasuje do dzielnika 12. Liczba i nazwy sprawdzeń bez zmian (19).
- Zależności silnika: dodano `WpfApp4.Emu.Cpu.I8086` i `WpfApp4.Emu.Machines.Pc`. Klasy `CascadedPic8259` i `AtDmaController` leżą w wpfApp4 w `Machines.Pc`, a nie w `Devices.Pc` jak w wpf-app. Dla właściciela: przeniesienie tych dwóch klas do `Devices.Pc` uwolniłoby silnik od maszyny. Nie robiono tego, bo to zmiana poza `ChipDemos`.
- Covox nie ma mapy portów (`IDevice`), więc tester używa nowego `ChipBus.Custom`. FDC i Sound Blaster dostają atrapy DMA (`NullFdcDma`, `NullSoundBlasterDma`), bo ich testery nie przesyłają danych.
- Grupy: FDC zostaje w grupie „Wieloplatformowe” (jak w wpf-app), reszta „IBM PC”.

**Weryfikacja:**

- `dotnet build` z `--no-incremental` dla `WpfApp4.Emu.ChipDemos`, `WpfApp4.Emu.ChipDemos.Tests` i `WpfApp4.Modules.ChipDemos.Tests`: 0 ostrzeżeń, 0 błędów.
- `WpfApp4.Emu.ChipDemos.Tests`: 128 zaliczonych, 0 niezaliczonych, 10 pominiętych (lista wyżej).
- `WpfApp4.Modules.ChipDemos.Tests`: 14 zaliczonych (w tym nowy test `Catalog_ListsThePcFamilyWithoutUiChanges`).
- `WpfApp4.Tests` z filtrem `McpServer|ModuleLoader|DependencyInjection`: zaliczone.
- Nie sprawdzono: uruchomienie aplikacji i MCP `chip_demos` na żywo (zgodnie z zadaniem), `import_verify` (bramka T13.05/T13.09 nie była częścią zadania).
- Hot path: `Pc8088Rig.Run` dostał marker `perf-reviewed 2026-12-03` (kod przeniesiony bez zmian, bez pomiaru).

---

## 10. Status etapu 3b (T13.14): AY-3-8910 i OPL2 (AdLib)

Zakres: rodzina AY-3-8910 / YM2149 oraz OPL2 (AdLib), na układach, które są w wpfApp4. Silnik nadal bez WPF; moduł UI i MCP bez zmian (lista z `ChipDemoCatalog.CreateAll()`).

**Przeniesiono (demonstracja, id, testy w `tests/Emulation/WpfApp4.Emu.ChipDemos.Tests`):**

| Demonstracja | Id | Testy |
| :--- | :--- | :--- |
| `AyTonesDemo` (tony, szum, mikser, głośność, porty R14) | `ay8910.tones` | `AyDemoTests` (9 sprawdzeń) |
| `AyEnvelopesDemo` (16 kształtów obwiedni, okres, restart R13) | `ay8910.envelopes` | `AyDemoTests` (198 sprawdzeń), `ChipDemoScenarioLiveTests.AyTriangleScenario_*` (odskoczony) |
| `AyTuneDemo` (melodia „Ody do radości”, bas, perkusja na C) | `ay8910.tune` | `AyDemoTests` (3 sprawdzenia; 2 testy: audio i rejestry melodii) |
| `AdLibOpl2Demo` (wykrywanie timerami, F-Number, ADSR, FM/addytywny, fale, tremolo, wibrato, 9 kanałów, rytm) | `opl2.voices` | `AdLibOpl2DemoTests` (25 sprawdzeń, test interaktywny) |

Testery rejestrów (`RegisterTesterDemo`): `regs.ay8910` (już był w źródle w `ChipCatalog`) i nowy `regs.opl2` (porty 0x388/0x389, tylko zapis). Tester OPL2 nie istnieje w wpf-app; dodany, bo zadanie wymienia testery AdLib.

Projekt `WpfApp4.Emu.ChipDemos` dostał referencję do `WpfApp4.Emu.Music.AdLib` (w dół: Music.AdLib zależy tylko od Music.Contracts i Abstractions).

**Pominięto:** nic z zakresu etapu 3b. Test `AyTriangleScenario_ShouldLoadShapeIntoR13OnLiveChip` został przywrócony (liczba pominiętych testów w projekcie spadła z 10 do 9; pozostałe to rodziny 6502/6809/ACIA/PET/SID, poza tym etapem).

**Różnice API względem wpf-app:**

- `AdLibOpl2` jest w wpfApp4 w `WpfApp4.Emu.Music.AdLib` (w wpf-app w `Devices.Pc`). Użyte członki (`Out`, `In`, `Advance`, `ReadSamples`, `OutputSampleRate`) są zgodne, zmieniono tylko `using`.
- `Ay38910` i `PcmRing` (`WpfApp4.Emu.Devices.Audio`) — sygnatury użyte w demonstracjach zgodne z wpfApp4 (kompilacja bez poprawek API).
- Sound: demonstracje AY i OPL2 mają werdykt (checks), nie tylko odsłuch.

**Weryfikacja:**

- `dotnet build` `WpfApp4.Emu.ChipDemos` (`--no-incremental`): 0 ostrzeżeń, 0 błędów.
- `WpfApp4.Emu.ChipDemos.Tests`: 136 zaliczonych, 0 niezaliczonych, 9 pominiętych (wszystkie z innych rodzin).
- `WpfApp4.Modules.ChipDemos.Tests`: 15 zaliczonych (w tym nowy `Catalog_ListsAyAndOpl2WithoutUiChanges`).
- `WpfApp4.Tests` z filtrem `McpServer|ModuleLoader|DependencyInjection`: 95 zaliczonych.
- Nie sprawdzono: uruchomienie aplikacji i MCP na żywo (zgodnie z zadaniem), `import_verify`.
- Hot path: pętle `OnStep` demonstracji AY/OPL2 przepisują próbki przez `EmitSample` (już oznaczone `perf-reviewed 2026-12-03` w `ChipDemo`); bez osobnego pomiaru.

---

## 11. Status etapu 3c (T13.11): rodzina C64 i 6502

Zakres: CIA 6526, VIC-II, SID 6581, testy VIA 6522 (rejestr przesuwny i handshake) i PIA 6820 (łącze dwóch PIA), CPU 6809 (ALU), PET CRTC 80 kolumn oraz testery rejestrów CIA, VIC-II i SID. Silnik nadal bez WPF; moduł UI i MCP bez zmian (lista z `ChipDemoCatalog.CreateAll()`).

**Przeniesiono (demonstracja, id, testy w `tests/Emulation/WpfApp4.Emu.ChipDemos.Tests`):**

| Demonstracja | Id | Testy |
| :--- | :--- | :--- |
| `Cia6526TimersDemo`, `Cia6526TodDemo`, `Cia6526SerialDemo`, `Cia6526JoystickDemo` (CIA 6526) | `cia6526.timers`, `cia6526.tod`, `cia6526.serial`, `cia6526.joystick` | `Cia6526DemoTests` (nowy plik) |
| `VicIIRasterDemo`, `VicIISpritesDemo`, `VicIIModesDemo` (VIC-II, bez podglądów obrazu) | `vic2.raster`, `vic2.sprites`, `vic2.modes` | `VicIIDemoTests` (nowy plik) |
| `SidVoicesDemo` (SID, trzy głosy i obwiednia) | `sid.voices` | `SidVoicesDemoTests` (nowy plik), `SidVoicesChord_ShouldBeToggle` w `ChipDemoFamilyTests` (przywrócony) |
| `SidFilterDemo`, `SidDigiDemo`, `SidPotsDemo` (SID, filtr, sample, pady) | `sid.filter`, `sid.digi`, `sid.pots` | `SidAdvancedDemoTests` (nowy plik) |
| `Via6522ShiftHandshakeDemo` (VIA 6522, rejestr przesuwny i handshake) | `via6522.shift-handshake` | `Via6522DemoTests` (3 testy odskoczone, plik zastąpiony wersją z wpf-app) |
| `Pia6820LinkDemo` (dwa PIA, przesyłanie bajtów) | `pia6820.link` | `Pia6820DemoTests` (2 testy odskoczone) |
| `Cpu6809AluDemo` (CPU 6809, ALU 16-bit) | `cpu.6809.alu` | `ChipDemoScenarioLiveTests.Cpu6809AluScenario_*` (odskoczony) |
| `PetCrtc80Demo` (CRTC 6545, 80 kolumn) | `pet.crtc80` | `ChipDemoScenarioLiveTests.PetCrtc80ScrollScenario_*` (odskoczony) |

Testery rejestrów (`RegisterTesterDemo`): `regs.cia6526`, `regs.vic2`, `regs.sid` (nowe wpisy w `ChipCatalog`; rejestry i tryby odczytu jak w wpf-app). Razem w `ChipCatalog` 18 testerów.

Moduł: nowy test `Catalog_ListsC64FamilyWithoutUiChanges` (`WpfApp4.Modules.ChipDemos.Tests`) sprawdza, że lista pokazuje nowe demonstracje i testery bez zmian UI.

**Pominięto:**

- `Acia6551Demo` (ACIA 6551 SuperPET): demonstracja używa `SuperPetAcia6551` z wpf-app (`Machines/Pet`), którego nie ma w wpfApp4. Typ `Mos6551` (`WpfApp4.Emu.Machines.C64/Serial/`) da się użyć bez maszyny, ale ma inny model: brak `ReceiveByte` (wstrzykiwanie bajtu z błędem parity/framing), `SetModemLines` i odczytu `Peek`; sygnały idą przez `TrySendToComputer` i `SetDeviceLines`. Demonstracja nie została przeniesiona. Test `AciaTxScenario_ShouldRecordSendOnLiveChip` zostaje `Skip` z powodem w komunikacie. Do zrobienia: osobna demonstracja na `Mos6551` (5 scenariuszy).
- Rodzina SID: w wpf-app są 4 demonstracje SID (`sid.voices` i 3 z `SidAdvancedDemos`), a nie 7 jak w poleceniu. Przeniesiono wszystkie 4.
- Pozostają w katalogu wpf-app bez zmian: PET (`PetKeyboardPia`, `PetIeee488`, `PetUserPortVia`) i Atari, zgodnie z §4 i etapem 3d.

**Różnice API i odstępstwa od wpf-app:**

- Kod demonstracji CIA, VIC-II, SID, VIA, PIA, 6809 i PET CRTC kompiluje się po zmianie samych przestrzeni nazw (`WpfApp.Emu.*` → `WpfApp4.Emu.*`, `Devices.Pia6820` → `Devices.Pia`). Sygnatury `Cia6526`, `VicII`, `Mos6581Sid`, `Via6522`, `Pia6820`, `Crtc6545` i `Cpu6809` zgodne z wpfApp4.
- Via6522 w wpfApp4 liczy bit w trybach z zegarem T2 jako 2·(N+2) takty (`ShiftPeriod`), w wpf-app jako N+2. Układu nie zmieniano. Demonstracja `Via6522ShiftHandshakeDemo` ma stałą `T2BitCycles = 2 * (1 + 2)` zamiast 3 w czterech miejscach (tryby 1, 4, 5). Bez tego 2 testy (tryb 1 wejścia i tryb 5 wyjścia z IFR2) nie przechodziły; wszystkie asercje zostały bez zmian.
- Projekt `WpfApp4.Emu.ChipDemos` dostał referencję do `WpfApp4.Emu.Cpu.M6809` (dla `Cpu6809AluDemo`). Referencji do `Machines.C64` nie dodano, bo ACIA została pominięta.

**Weryfikacja:**

- `dotnet build --no-incremental` dla `WpfApp4.Emu.ChipDemos`, `WpfApp4.Emu.ChipDemos.Tests` i `WpfApp4.Modules.ChipDemos.Tests`: 0 ostrzeżeń, 0 błędów.
- `WpfApp4.Emu.ChipDemos.Tests`: 166 zaliczonych, 0 niezaliczonych, 1 pominięty (ACIA, z powodem wyżej). Wcześniej w tym projekcie było 9 pominiętych testów z innych rodzin; wszystkie 8 pozostałych przywrócono (Via 3, Pia 2, SID 1, PET CRTC 1, 6809 1). Przywrócone testy nie mają osłabionych asercji.
- `WpfApp4.Modules.ChipDemos.Tests`: 16 zaliczonych.
- `WpfApp4.Tests` z filtrem `McpServer|ModuleLoader|DependencyInjection`: 95 zaliczonych.
- Nie sprawdzono: uruchomienie aplikacji i MCP `chip_demos` na żywo (zgodnie z zadaniem), `import_verify`.
- Hot path: nowy kod to demonstracje (poza pętlą emulatora) i stała `T2BitCycles`. Bez nowych pomiarów i bez markerów `perf-reviewed`.

## 12. Status etapu 3d (T13.12): rodzina Atari 800

Zakres: demonstracje ANTIC, GTIA, POKEY i POKEY audio na układach z wpfApp4 (`Machines.Atari800/Chips`, `Devices.Pokey`). Źródło w wpf-app nie było kopiowane jako całość; przeniesiono cztery pliki demonstracji i ich testy.

**Przeniesiono:**

| Demonstracja | Id | Plik w wpfApp4 | Testy |
| :--- | :--- | :--- | :--- |
| ANTIC, 14 trybów listy wyświetlania | `atari.antic` | `Demos/AtariAnticDemo.cs` | `AtariChipDemoTests` (`DedicatedChipDemoPasses`, `AnticDemoProvidesAllDisplayModesAndRefreshesFrame`) |
| GTIA, test podstawowy | `atari.gtia` | `Demos/AtariChipDemo.cs` (`"gtia"`) | `DedicatedChipDemoPasses`; `GtiaModeChoiceUpdatesFrameAndSurvivesReset` pominięta (patrz niżej) |
| POKEY, klawiatura i Shift | `atari.pokey` | `Demos/AtariChipDemo.cs` (`"pokey"`) | `DedicatedChipDemoPasses`, `GtiaDemoProvidesFrameAndPokeyDemoProvidesAudio` |
| POKEY, cztery kanały audio | `atari.pokey.audio` | `Demos/AtariPokeyAudioDemo.cs` | `DedicatedChipDemoPasses` |

Testery rejestrów (`ChipCatalog`, po jednym wpisie na układ, id `regs.antic`, `regs.gtia`, `regs.pokey`): ANTIC (DMACTL, DLISTL/H, CHBASE, WSYNC, VCOUNT, NMIEN, NMIST), GTIA (TRIG0, PAL, COLPF0, COLBK, PRIOR, CONSOL), POKEY (AUDF1, AUDC1, AUDF2, AUDC2, AUDCTL, KBCODE, RANDOM, IRQST, SKSTAT). Zapis SKCTL nie jest testowany, bo ma ten sam adres co SKSTAT.

Test `Catalog_ListsAtariFamilyWithoutUiChanges` (`WpfApp4.Modules.ChipDemos.Tests`) sprawdza, że cztery demonstracje i trzy testery są w katalogu bez zmian w widoku.

**Różnice API (wpf-app → wpfApp4):**

- Nazwy typów i sygnatury, których używają demonstracje, są zgodne: `AtariAntic(Func<ushort,byte>, AtariGtia, bool pal, ...)`, `AtariGtia`, `AtariPokey` (`Read`, `Write`, `Advance`, `ReadSamples`, `SetKey`, `ReadAudioRegister`), stałe `CyclesPerLine`, `Width`, `Height`, `PalClockHz`, `NtscClockHz`.
- Przestrzenie nazw: wpf-app `WpfApp.Emu.Chips.Atari` → wpfApp4 `WpfApp4.Emu.Machines.Atari800.Chips` (ANTIC, GTIA, POKEY; RootNamespace projektu `Devices.Pokey` to też `Machines.Atari800.Chips`).
- ANTIC i GTIA są w wpfApp4 publicznymi typami z publicznym konstruktorem, więc demonstracje tworzą własne instancje. **Nie zmieniano `Machines.Atari800`** (ani pliku, ani zachowania). Nie było potrzeby dodawać dostępu.
- Różnica zachowania: `AtariPalette.cs` w wpfApp4 ma inną paletę niż w wpf-app (poziomy luminancji `luminance / 15` zamiast `0.22 + 0.045·L`, nasycenie 0.28 zamiast 0.72, wzór YIQ dla NTSC, `Gray()` z ograniczeniem do 255). Efekt: `GtiaModeChoiceUpdatesFrameAndSurvivesReset` daje dla GTIA 9 cztery kolory zamiast szesnastu. Test pominięto (`Skip` z powodem); asercje nie zmieniano. Do decyzji: która paleta jest właściwa, i wtedy przywrócić test.
- Zależności projektu `WpfApp4.Emu.ChipDemos`: dodano referencje do `WpfApp4.Emu.Machines.Atari800` i `WpfApp4.Emu.Devices.Pokey`. Nie ma cyklu (żaden z nich nie zależy od ChipDemos).

**Pominięte:**

- Test `GtiaModeChoiceUpdatesFrameAndSurvivesReset` (patrz wyżej).
- Nie przeniesiono testów z `Devices/Atari` i `Machines` w wpf-app (`AtariAnticTests`, `AtariGtiaTests`, `AtariPokeyTests`, `Atari800MachineTests`): testują układy, nie demonstracje, i nie są częścią etapu 3d.
- Brak projektu `WpfApp4.Emu.Machines.Atari800.Tests`; testy modułu są w `tests/Modules/WpfApp4.Modules.Atari800.Tests`.

**Weryfikacja:**

- `dotnet build WpfApp4.slnx --no-incremental`: 0 ostrzeżeń, 0 błędów.
- `WpfApp4.Emu.ChipDemos.Tests`: 172 zaliczone, 0 niezaliczonych, 2 pominięte (ACIA z etapu 3c, GTIA tryb 9 z tego etapu).
- `WpfApp4.Modules.ChipDemos.Tests`: 17 zaliczonych (w tym nowy `Catalog_ListsAtariFamilyWithoutUiChanges`).
- `WpfApp4.Modules.Atari800.Tests`: 61 zaliczonych.
- `WpfApp4.Tests` z filtrami `McpServer` (74), `ModuleLoader` (13), `DependencyInjection` (8): 95 zaliczonych, 0 niezaliczonych.
- Nie uruchamiano aplikacji ani MCP na żywo. Nie wykonano `import_verify` ani `import_drift` dla plików Atari.
- Hot path: demonstracje są poza pętlą emulatora; nie dodano kodu do `Machines.Atari800` ani `Devices.Pokey`. Bez nowych pomiarów i bez markerów `perf-reviewed`.

---

## 13. MCGA (IBM PS/2 25/30): oszacowanie, nie przeniesiono (T15.20)

Stan: w WpfApp4 nie ma klasy MCGA, płyty PS/2 z planarem `mcga` ani podglądu MCGA. Klucze profili PS/2 (`Ps2Model30Key` = `ibm-ps2-30` itd.) są w `PcBoards.cs`, ale bez karty MCGA.

Źródło w wpf-app i rozmiar:

| Część | Plik | Rozmiar | Ocena |
| :--- | :--- | :--- | :--- |
| Adapter | `Machines/Pc/McgaAdapter.cs` (z enumem `McgaMode`) | 428 linii | średni |
| Podgląd | `ChipDemos/Picture/Modes/McgaPictureModes.cs` | 128 linii | mały |
| Testy adaptera | `McgaAdapterTests`, `McgaModesTests` | 71 + 311 linii | średni |
| Testy PS/2 | `Ps2FamilyTests`, `Ps2Model30Tests`, `Ps2McgaDiagTests` | 203 + 230 + 63 linii | duży (zależą od płyty) |
| Wiring płyty | `PcBus`, `PcHardware`, `PcMachine`, `PcSwitches` | ok. 20 odwołań do `mcga` | duży (zależy od T15.04/T15.19) |

Zależności adaptera: tylko `IPcDacDisplay`, `IPortMapped` i `PortRange`, a wszystkie są już w `WpfApp4.Emu.Abstractions`. Nie potrzebuje sekwensera ani kontrolera grafiki VGA (MCGA nie jest podzbiorem VGA). Rejestry CRTC/tryb/kolor są zgodne z CGA i są w samym adapterze.

Oszacowanie: sam adapter z testami to rozmiar średni, bez nowych pakietów. Podgląd jest mały, jeśli adapter już jest. Cała karta razem z płytą PS/2 25/30 to rozmiar duży i zależy od T15.

Propozycja (T15.20):
1. `McgaAdapter` do `src/Emulation/WpfApp4.Emu.Machines.Pc/` obok `VgaAdapter` (tam są już karty graficzne PC). Przy przenoszeniu: `ReadMemory`/`WriteMemory` są na ścieżce pamięci, więc potrzebny marker `perf-reviewed` i pomiar (`lock (_gate)` w właściwościach też do przeglądu).
2. Wpięcie do planaru `ibm-ps2-30` (klucz już istnieje) razem z profilami PS/2 z T15.19.
3. `McgaPictureModes.cs` do `Picture/Modes`, wpis `mcga` w `PictureModeCatalog` i siedem testów MCGA z wpf-app (`PicturePreviewPcTests`, sekcja MCGA) zamiast obecnego testu Skip `Mcga_PreviewTestsWaitForTheMcgaAdapter`.

---

## 14. Status etapu 3e: podglądy obrazu

Zakres: podglądy obrazu w trybach graficznych układów (`picture.<układ>`), z klatką obrazu (`DemoCapabilities.Frame`), rodzina Graphics. Źródło: `wpf-app/src/Emulation/ChipDemos/WpfApp.Emu.ChipDemos/Picture`.

**Przeniesiono (7 demonstracji, 19 trybów):**

| Demonstracja (id) | Układ w WpfApp4 | Tryby | Grupa |
| :--- | :--- | :--- | :--- |
| `picture.tms9918` | `Machines.Msx/Tms9918/Tms9918a` | Graphics II, Multicolor (2) | MSX |
| `picture.cga` | `Machines.Pc/PcVideo` (brak osobnej klasy CGA; tryby CGA programowane przez `SetCgaMode`/`SetCgaColorSelect`/`Write`) | 320 (2 palety × 2 jasności), 640 (5) | IBM PC |
| `picture.ega` | `Machines.Pc/EgaAdapter` | 0Dh, 0Eh, 10h (3) | IBM PC |
| `picture.vga` | `Machines.Pc/VgaAdapter` | 13h, 12h (2) | IBM PC |
| `picture.vicii` | `Devices.VicII/VicII` | hires, multicolor (2) | Commodore |
| `picture.ted` | `Machines.Plus4/Ted7360` | hires, multicolor (2) | Commodore |
| `picture.cpc` | `Machines.Cpc/CpcGateArray` + `Devices.Crtc/Crtc6545` | tryb 0, 1, 2 (3) | Amstrad CPC |

Kod trybów przeniesiono bez zmian logiki: zmieniono tylko przestrzenie nazw (`WpfApp.*` → `WpfApp4.*`, VIC-II w `Devices.VicII`, TMS9918 w `Devices.Tms9918`). Wszystkie wywołania API zgodne z wpfApp4 (kompilacja bez poprawek).

Testy (`tests/Emulation/WpfApp4.Emu.ChipDemos.Tests/PicturePreview*Tests.cs`): `PicturePreviewDemoTests` (każdy tryb każdego układu: ramka = kwantyzacja piksel po pikselu, proporcje 4:3, katalog), `PicturePreviewPcTests` (EGA, VGA, CPC/PC), `PicturePreviewCommodoreTests` (ograniczenia komórek VIC-II i TED), `PicturePreviewCpcTests` (pióra CPC). Wynik: wszystkie zaliczone.

**Pominięto z powodem:**

- MCGA (`picture.mcga`, 3 tryby): brak układu w WpfApp4. Patrz §13. Test `Mcga_PreviewTestsWaitForTheMcgaAdapter` jest `Skip` z powodem.
- Wczytywanie plików obrazu z dysku: `PictureLibrary` (katalog `media/sample-images`), parametr `image` i `PictureFileLoader` (WPF) nie są przeniesione. Katalogu `media/sample-images` nie ma w wpfApp4, więc lista byłaby pusta. Demo pokazuje wzorzec testowy. `PicturePreviewDemo.SetPicture` zostaje w silniku, a UI nie podaje jeszcze obrazu. Do zrobienia: loader WPF w module i parametr `image`. Testy wpf-app `PicturePreviewTests` (loader PNG, galeria `PICTURE_DIAG`) nie są przeniesione z tego samego powodu.
- Zmieniona asercja: test `Demo_ShouldRenderFrameAndFollowParameters` z wpf-app nie sprawdza już `SelectedPicturePath` (parametru `image` już nie ma). Reszta asercji bez zmian.

**Widok i MCP (minimalne rozszerzenie):**

- Silnik: `ChipDemo.Snapshot().Frame` (ramka ARGB) już istniało; teraz jest pokazywana.
- Widok `ChipDemosView.xaml`: `Image` pod opisem dema, widoczny, gdy demo ma ramkę (bez logiki w code-behind). `ChipDemosViewModel.FrameImage` zamienia ramkę na obraz WPF (`Services/DemoFrameBitmap.cs`), z proporcją piksela. Obraz jest odświeżany tylko przy zmianie wersji ramki.
- Kontrakt: `IChipDemosController.GetFrame(demoId)` zwraca `ChipDemoFrameInfo` (rozmiar ramki, rozdzielczość trybu, proporcja piksela, wersja, ARGB).
- MCP `chip_demos`, akcja `frame` (`demo`, opcjonalnie `filePath`): zwraca PNG w `pngBase64` albo zapisuje do `filePath` (`savedPath`). Odpowiedź ma też `width`, `height`, `resolution`, `pixelAspect`, `version`. PNG jest surowy (bez rozciągnięcia do proporcji); proporcję podaje `pixelAspect`.

**Poprawka: `cpu.6809.alu` nie dawał werdyktu.** Przyczyna: `Cpu6809AluDemo` trzymał CPU jako `null!` i tworzył go dopiero w `OnReset`. Strona czyta migawkę (`Snapshot`) przy wyborze dema, zanim wystartuje jakikolwiek reset, więc `ReadRegisters` rzucało `NullReferenceException`. Wybór dema w `ChipDemosViewModel.Run` padał, więc żaden werdykt nie powstawał. Test jednostkowy przechodził, bo tworzył demo i resetował je ręcznie. Naprawa: CPU tworzony w konstruktorze demo (zmiana tylko w `Cpu6809AluDemo.cs`). Testy regresji: `ChipDemoScenarioLiveTests.Cpu6809AluDemo_ShouldSnapshotBeforeAnyReset` i `ChipDemosViewModelTests.Run_6809Scenario_GivesAVerdict` (tryby auto i interactive). Inne dema tego wzorca nie mają (`= null!` był tylko tutaj).

**Weryfikacja:**

- `dotnet build` `WpfApp4.Emu.ChipDemos` i testów: 0 ostrzeżeń, 0 błędów.
- `WpfApp4.Emu.ChipDemos.Tests`: 287 zaliczonych, 0 niezaliczonych, 3 pominięte (ACIA, GTIA tryb 9 z etapu 3d, MCGA).
- `WpfApp4.Modules.ChipDemos.Tests`: 22 zaliczone (w tym `Catalog_ListsThePictureDemosWithoutUiChanges`, `Frame_OfAPictureDemo_IsShownAndSentToMcp`, `Run_6809Scenario_GivesAVerdict`).
- `WpfApp4.Tests` z filtrem `McpServer|ModuleLoader|DependencyInjection|Localization`: 100 zaliczonych (w tym `ChipDemos_FrameAction_ReturnsPngOrWritesFile`).
- Nie uruchamiano aplikacji ani MCP na żywo (zgodnie z zadaniem). Nie wykonano `import_verify`.
- Hot path: podglądy nie są w pętli emulatora (render przy zmianie parametru). Nie dodano kodu do `Machines.*` poza przenoszonymi trybami, które wywołują istniejące adaptery.
