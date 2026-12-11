# T11 · IBM PC 5150 / XT 5160: rdzeń (etap 1)

Status: **częściowo**. Jądro maszyny i układy działają. Boot prawdziwego GLaBIOS z dyskietką DOS 360 KB dochodzi do `A>`,
a `VER` pokazuje „Version 3.30” (test `PcDosBootTests`, pomijany bez obrazu). Stacja A przyjmuje obrazy 160 KB–1,44 MB.
Klawisze F1–F10 trafiają do BIOS-u jako kody set 1 (make/break).
Zapis stanu (F5/F9) działa dla zestawu bez EGA, XT-IDE, kart dźwiękowych, LPT1 i portu gier; te zestawy zwracają odmowę („cannot be saved to a state”).
Testy wideo CGA (320×200, 640×200, rejestry 3D8h/3D9h, tekst 40 i 80 kolumn) i MDA (atrybuty, 3B8h) są przeniesione i przechodzą bez zmian w rdzeniu.
Nie zrobiono: karty rozszerzeń i MCP na pełnym zakresie (etap 2), zapis stanu dla kart dźwiękowych i XT-IDE.
Punkty `import_check` nie są odhaczone (robi je użytkownik).

## 1. Rozpoznanie (T11.01)

Źródło: `wpf-app/src/Emulation/Machines/WpfApp.Emu.Machines/Pc` (część XT) i `Devices/WpfApp.Emu.Devices/Pc`.
Testy źródłowe: `test/Emulation/WpfApp.Emu.Tests` (`AllPcProfilesBootTests`, `Devices/*`, `ChipDemos/*`) oraz
`test/Emulation/WpfApp.Emu.Conformance.Tests/Machines/PcBiosTests.cs`.

### Co przeniesiono (nowe projekty w wpfApp4)

| Źródło (wpf-app) | Cel (wpfApp4) | Uwagi |
|---|---|---|
| `Devices/Pc/Pic8259.cs`, `Pit8253.cs`, `Ppi8255.cs`, `Dma8237.cs`, `PcSpeaker.cs`, `PostCodePort.cs` | `src/Emulation/WpfApp4.Emu.Devices.Pc` | tylko zmiana przestrzeni nazw |
| `Machines/Pc/PcBus.cs` | `src/Emulation/WpfApp4.Emu.Machines.Pc/PcBus.cs` | **przepisane w odchudzonej wersji**, tylko jądro XT (patrz §4) |
| `Machines/Pc/PcVideo.cs` | `WpfApp4.Emu.Machines.Pc/PcVideo.cs` | kopia 1:1 (zmiana przestrzeni nazw); CGA, MDA, także Hercules (nieużywany) |
| `Machines/Pc/PcMachine.cs`, `PcHardware.cs`, `PcSwitches.cs` | `WpfApp4.Emu.Machines.Pc` | uproszczone (patrz §4) |
| `test/.../Devices/Pic8259Tests`, `Pit8253Tests`, `Pit8253CycleInvariantTests`, `Ppi8255Tests`, `Dma8237Tests`, `PcSpeakerTests`, `PostCodePortTests` (tylko test czysty) | `tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests` | |
| `test/.../Devices/Fdc765Tests.cs` | `tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests` | testuje `Fdc765` z `WpfApp4.Emu.Devices.Commodore` (ponownie użyty) |
| `test/.../Machines/PcBiosTests` (Conformance) | `tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/PcRealBiosTests.cs` | nowy test na prawdziwym GLaBIOS, pomijany bez ROM-u |

### Co już istnieje w wpfApp4 i zostało ponownie użyte (nie powielono)

| Element | Gdzie w wpfApp4 | Uwagi |
|---|---|---|
| Procesor 8088/8086 | `WpfApp4.Emu.Cpu.I8086` (T10) | `Cpu8086(bus, ports, is8088, exactTiming)`; FPU 8087 nie podłączony w etapie 1 |
| FDC 765, `FloppyDrive`, `FloppyFormats` (160K–1.44M), `DskImage`, `RawDiskImage` | `WpfApp4.Emu.Devices.Nec/Fdc` i `WpfApp4.Emu.Devices.Floppy/Fdc` | już istnieje; nie kopiowano. Dyskietki PC: `FloppyFormats.IbmPc` (160 KB–1,44 MB, format z rozmiaru pliku) |
| CRTC 6545 (CGA/MDA) | `WpfApp4.Emu.Devices.MosTechnology/Crtc/Crtc6545.cs` | już istnieje; wersja w wpfApp4 jest nowsza (cache rejestrów) |
| `ISpeakerSource`, `IPostCodeSource`, `IPortMapped`, `IDevice`, `IBus`, `IPortBus`, `IPcGraphicsDisplay`, `ICgaGraphicsDisplay` | `WpfApp4.Emu.Abstractions` | już są (HostSources.cs identyczne co do treści, różnią się końcami linii) |
| `Machine`, `MachineTiming`, `MachineProfile`, `BuiltMachine`, `ProfileException` | `WpfApp4.Emu.Runtime` | już są |
| Konfiguracja kart i płyt PC (`PcBoards`, `PcCards`, walidator) | `WpfApp4.Emu.Machines.Pc.Configuration` | już są; etap 1 jej nie używa (zostaje na T12/T17) |
| `Music.AdLib` (OPL2) | `WpfApp4.Emu.Music.AdLib` | nie używany w etapie 1 (karta AdLib to T12) |
| `Media.Pc` (FAT12, HDD) | `WpfApp4.Emu.Media.Pc` | nie używany w etapie 1 |

### Pliki różniące się od wpf-app (`import_drift`, nie nadpisywano)

- `WpfApp4.Emu.Devices.Commodore` (16 różnych): ponownie użyte `Fdc/FloppyDrive.cs`, `Fdc/RawDiskImage.cs`, `Fdc/Wd1793.cs` różnią się od wpf-app; zostawiono wersję wpfApp4.
- `WpfApp4.Emu.Abstractions` (5 różnych), `WpfApp4.Emu.Runtime` (1 różny), `WpfApp4.Emu.Cpu.I8086` (0 różnych): nie zmieniano.
- Żaden współdzielony projekt nie został zmieniony w tym etapie (patrz §7, T11.05 — historia commitów).

### Co wpf-app ma, a wpfApp4 jeszcze nie (poza zakresem etapu 1)

`Devices.Hdd` (XT-IDE, 1156 linii), `Devices.Cassette` (981), `Devices.Console` (427, `ConsolePort`), `Machines/Serial`
(222), `Devices.Crtc` (już jest w wpfApp4 jako część `Devices.C64`), `Devices.Pc` `Uart8250`, `ParallelPort`, `Covox`,
`SoundBlaster`, `AdLibOpl2` (w wpfApp4 jest `Music.AdLib`), `Kbc8042`, `Cmos146818`, `CascadedPic8259`, `AtBus`,
`EgaAdapter`, `VgaAdapter`, `McgaAdapter`, `PcGamePort`, `PcSerialMouse`, `PcCom1Binding`, `Pc386Machine`, `PcAtMachine`.

## 2. Pliki ROM i obrazy dyskietek (T11.03)

Lokalny katalog: `roms/ibm-pc-5150/` (w repo jest wpisany w `.gitignore` regułą `**/roms/*`; `git status` tych plików nie
pokazuje, `git check-ignore` potwierdza). Kopiowanie nie było potrzebne, bo ROM-y już tam leżały.

| Plik | Rozmiar | CRC32 | Rola | Stan |
|---|---|---|---|---|
| `ibm-pc-5150-glabios.rom` | 8192 B | `D92D7981` | BIOS GLaBIOS 8 KiB (FE000h) | obecny, używany w testach boot |
| `ibm-pc-5150-glabios-emu.rom` | 8192 B | `8D3DB8F5` | wariant GLaBIOS (emulatorowy) | obecny, nieużywany |
| `ibm-pc-5150-original-40k.rom` | 40960 B | – | oryginalny zestaw BASIC + BIOS (F6000h–FFFFFh) | **brak** (w wpf-app jest tylko manifest, bez pliku) |
| `ibm-pc-cassette-basic-32k.rom` | 32768 B | – | IBM Cassette BASIC | **brak** (tylko manifest) |

Licencja: **GLaBIOS jest na GPLv3**. Plików nie dołączono do repo (są w ignorowanym `roms/`); nie dodawać ich do gita.

Obrazy dyskietek (nie ROM-y, nie kopiowano do repo):

- 360 KB: `C:\Users\przem\source\wpf-app\media\dos\packages\pc-dos-3.30\IBM330_1.IMA` (PC DOS 3.30, dysk 1, sygnatura 55AA, OEM „IBM  3.3”).
  Test `PcDosBootTests` szuka go najpierw w zmiennej środowiskowej `WPFAPP4_PC_DOS360`, potem w tej ścieżce.
- 720 KB: `E:\emulators\personal-007\assets\dos\freedos-1.4-boot-720k.img` (FreeDOS 1.4).
- 1,44 MB: `E:\emulators\cpu-vibe-011\tests\CpuVibe.IbmPc5150.Tests\Floppies\freedos-1.3-boot-144.img` (FreeDOS 1.3).

## 3. Testy

| Projekt | Wynik | Uwagi |
|---|---|---|
| `tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests` | 91 zaliczonych, 0 pominiętych, 0 niepowodzeń | PIC, PIT, PPI, DMA, głośnik, POST, FDC 765, perf układów, **720K i 1,44M zapis sektora** (`PcFloppyImageSizesTests`), **migawki układów i FDC w trakcie polecenia** (`PcChipStateTests`, `PcFdcStateTests`) |
| `tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests` | 102 zaliczone, 0 pominiętych, 0 niepowodzeń (bez lokalnych obrazów testy DOS-a się pomijają) | pamięć, klawiatura, POST, perf magistrali, boot GLaBIOS, **boot DOS 3.30 do `A>` i `VER`** (`PcDosBootTests`), **rozmiary obrazów stacji A** i **F1–F10 make/break** (`PcFloppyAndKeyboardTests`), **wideo CGA 320/640, tekst 40/80, MDA** (`PcVideoGraphicsTests`, `PcVideoText40Tests`, `MdaTextTests`), **zapis i wczytanie stanu** z deterministycznym wznowieniem (`PcSaveStateTests`, także na prawdziwym GLaBIOS) |
| `tests/Modules/WpfApp4.Modules.Pc.Tests` | 37 zaliczonych, 0 pominiętych, 0 niepowodzeń | w tym klawisze funkcyjne w `PcViewModel` (`FunctionKeys_…`), **zapis i wczytanie stanu w sesji** (`SaveState_ThenLoad_…`), odmowa dla EGA |

Boot prawdziwego GLaBIOS bez dyskietki (`PcRealBiosTests.Boot_ShouldRunPostAndReportNoDisk`): ekran
`GLaBIOS … RAM [640 KB OK] Video [CGA] … Disk Boot Fail`.

Boot DOS (`PcDosBootTests`): GLaBIOS nie ma zegara RTC, więc pyta o datę („Enter new date”) i godzinę („Enter new time”).
Test odpowiada na klawiaturze XT (`01-01-80`, `12:00:00`), potem DOS ładuje się do `A>`. Pierwsza próba z datą `12-03-26`
dała „Invalid date”; nie zbadano dlaczego (format daty BIOS-u), a `01-01-80` jest przyjęta.

Pominięte z powodu (nie przeniesiono, źródłowe testy zależne od części spoza etapu 1):

- `AllPcProfilesBootTests`: wiele profili (AT, PS/2, 386, EGA, XT-IDE); tylko 5150 w etapie 1.
- `PcMachineTests`, `PcHardwareConfigTests`, `PcConfigBiosTests`,
  `PcPeripheralProgramTests`, `PcSerialMouseTests`, `PcBusCovoxTests`, `PcBusSoundBlasterFmTests`,
  `PcHardDiskWritableTests`, `PcPresetsWritableDiskTests`, `PcPointingDeviceCmosTests`, `PcRomProviderBiosPreferenceTests`,
  `PcXtEgaProfileTests`, `XtBootDiagTests`, `CovoxProgramTests`, `EgaAdapterTests`, `Ps2McgaDiagTests`, `FirmwareBootTests`:
  używają Serial/XT-IDE/Covox/SB/EGA/VGA/MCGA, konfiguracji kart albo `CreateTestBios`.
- `CascadedPic8259Tests`, `AtIrq14DiagnosticTests`: układ AT (T14).
- `ChipDemos` (`Dma8237DemoTests`, `PcSpeakerDemoTests`, `Pit8253ModesDemoTests`, `PpiPicDemoTests`, `Pc8088RigTests`):
  wymagają projektu `ChipDemos` (T13).
- `BoardSwitchesTests`: wymaga konfiguracji płyt (T12/T17).

## 4. Odchylenia od źródła

- **PcBus odchudzony** do jądra XT: RAM, BIOS, CGA lub MDA, PIC, PIT, PPI, DMA, FDC 765 i POST. Usunięto COM1/LPT1, XT-IDE,
  AdLib/SB/Covox, EGA/VGA/MCGA, RTC, GLaDISK, magnetofon, konsolę terminala (ESC-sekwencje), joystick i mysz szeregową,
  model czasu CGA (wait states) i odświeżania DRAM (`TakeStallCycles`), koprocesor 8087. Wpływ: testy zależne od czasu
  dostępu CGA i odświeżania (timing-accuracy) nie są jeszcze możliwe.
- Wejście klawiatury: `PcBus.TypeCharacter(byte)` dla znaków i **`PcBus.SetKey(scanCode, down)`** dla klawiszy funkcyjnych
  (kody set 1: F1 = 3Bh … F10 = 44h, puszczenie = kod | 80h; źródło: IBM PC Technical Reference, tabela kodów klawiatury).
  Ekran PC (`PcViewModel`, `IConsoleKeyHandler`) wysyła F1–F10 przez `PcEmulatorSession.SetKey`; MCP `keyboard_send` z `toElement`
  idzie tą samą ścieżką. Strzałki i Alt/Ctrl z hosta nie są mapowane.
- Stacje A/B: `FloppyFormats.IbmPc` (160 KB–1,44 MB), format z rozmiaru obrazu. Kontroler XT (`atCompatible: false`) nie ma
  rejestru szybkości, więc obrazy 720 KB i 1,44 MB działają z czasem transmisji 250 kb/s; dane są poprawne.
- Zapis na dyskietkę idzie tak jak w pozostałych maszynach (`RawDiskImage`): sektor trafia do pliku obrazu przez
  `MediaFileVersion` (kopia `.bak`, plik zmieniony z zewnątrz nie jest nadpisywany). Nie ma buforu w pamięci do zapisu ręcznego.
- `PcMachine.Create(profile, bios, hardware)` wymaga BIOS-u (brak `CreateTestBios`). Zegar tylko 4 772 727 Hz.
- `PcHardware` ma `DriveB`, `RamKb`, `ExactTiming`, `MdaAdapter` (zamiast pełnej listy kart).
- Konstruktor `Fdc765` w wpfApp4 nie ma nazwanego parametru `atCompatibleFloppyController`; użyto pozycyjnego `false`.
- Źródłowy kod `PostCodePort`, `Pit8253`, `Ppi8255`, `Dma8237`, `PcSpeaker` nie zmieniony poza przestrzenią nazw.

- **Zapis stanu** (`PcSaveState`, JSON UTF-8 jak CPC/Kaypro/MSX): migawka CPU (`CpuSnapshot`), całej magistrali (`PcBusState`: RAM, DMA, PIC, PIT, PPI, POST, FDC, karta wideo i oba CRTC, rejestry 3D8h/3D9h i 3B8h, zegary przeliczeń). Dyskietki i ich obrazy nie są w stanie (zapis idzie do plików od razu); profil z pliku zmienia maszynę.
  - Zapis czeka najwyżej sekundę emulowanego czasu, aż FDC skończy polecenie: jego domknięcie to delegat, którego nie da się zapisać. Po czasie bez końca zapis zgłasza błąd.
  - Konfiguracja musi się zgadzać (CGA/MDA/Hercules, RAM); inaczej `InvalidDataException`, a maszyna startuje od zera.
  - Odmowa (`NotSupportedException`, komunikat `Emulator_StateUnsupportedStatus`) dla EGA, XT-IDE, AdLib, Sound Blastera, Covoxa, LPT1 i portu gier.
- **Zmiana we wspólnym projekcie (addytywna):** `WpfApp4.Emu.Devices.Nec/Fdc/Fdc765.cs` dostał `IsBusy`, `CaptureState`, `RestoreState` (nowy `Fdc765State.cs`). Nic istniejącego nie zmieniono. Przez to `import_drift` pokazuje `Fdc765.cs` jako różny od wpf-app; nie nadpisywano niczego z wpf-app.

## 5. Wydajność (AGENTS.md, Emulation Performance)

Oznaczenia `// perf-reviewed 2026-12-02` są w `PcBus`, `Pit8253`, `Ppi8255`. Zmierzone w Release/Debug testu (jedna próba):

- `PcBus.Advance` 10 M taktów: 0 B alokacji, ok. 0,1 ms.
- Maszyna (8088 w HLT + magistrala) 5 M taktów: 0 B na takt (sprawdzane z progiem 4 KiB na wywołanie `Run`), 464 ms,
  ok. 10,8 M taktów/s.
- PIT 8253 i PPI 8255, 10 M taktów: 0 B.

Porównania przed/po nie zrobiono: kod przeniesiono bez zmian w gorących ścieżkach, a PcBus jest nowym, odchudzonym jądrem.
Zmiany tej sesji (`SetKey`, mapowanie klawiszy, wybór formatu stacji) nie są w gorącej pętli; nie mierzono.

## 6. Następne kroki (poza etapem 1)

1. Karty (T12): COM/LPT, XT-IDE, AdLib (`Music.AdLib`), SB, Covox, EGA/CGA-kompatybilne karty, konfiguracja (`Pc.Configuration`).
2. Zapis stanu PC dla kart EGA, XT-IDE, dźwięku, LPT i portu gier (checklista `saveStatesF5F9`: partial; domyślny zestaw działa).
3. Interfejs i MCP (T11.14–T11.15): sprawdzenie w działającej aplikacji (boot, zrzut ekranu, debugger, nośniki).
4. `import_verify` i `import_check` wykonuje użytkownik.

## 7. Audit otwartych punktów T11 (stan na 2026-12-03, bez odhaczania)

Wszystkie punkty są w `docs/import/tasks/t11-pc-xt-core.md`; odhaczanie zostaje po stronie użytkownika.

| Punkt | Ocena | Dowód (plik) |
|---|---|---|
| **T11.05** zmiany we wspólnych projektach tylko dodające, w osobnym commicie; testy wszystkich maszyn zielone | **nie zrobione** | Commit `f727293` (etap 1) zmienił `src/Emulation/WpfApp4.Emu.Abstractions/MediaFileVersion.cs` (38 linii, z usunięciami) i testy `WpfApp4.Tests` (`MachineInstancesTests`, `ModuleLoaderTests`, `ViewModelsTests`) w tym samym commicie co rdzeń. Testów wszystkich maszyn nie uruchomiono (pełny zestaw zabroniony w tej pracy). |
| **T11.10** kontrakty: Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger; Joystick/Cartridge tylko jeśli maszyna je ma | **częściowo** | `src/Modules/WpfApp4.Modules.Pc/ViewModels/PcViewModel.cs` (`IEmulatorJoystickController`, `IConsoleKeyHandler`), baza `src/WpfApp4.Abstractions/ViewModels/RasterMachineViewModel.cs` daje Runtime, Capture, DisplayOptions, Speed, ProfileSelector, State, Debugger. Cartridge nie dotyczy PC (słusznie brak). **State działa częściowo:** `PcEmulatorSession.SaveState/LoadState` zapisują migawkę (`PcSaveState`) dla zestawu bez EGA, XT-IDE, dźwięku, LPT i portu gier; test `PcSaveStateTests` (także na GLaBIOS) i `SaveState_ThenLoad_…` w sesji. Checklista `saveStatesF5F9: partial`. Sprawdzenie w działającej aplikacji przez MCP nie było możliwe (T11.14). |
| **T11.11** MVVM bez code-behind, pędzle `DynamicResource`, napisy w `Strings.resx` i `Strings.pl.resx` | **w większości zrobione** | Brak plików `*.xaml.cs` w `src/Modules/WpfApp4.Modules.Pc`; `Resources/PcTemplates.xaml` używa `DynamicResource` (3 razy), bez kolorów na sztywno. `PcResourceTests` sprawdza klucze w obu plikach zasobów. Komunikaty MCP po angielsku są celowo poza UI (jak w ZX). |
| **T11.12** peryferia jak w oryginale; źródło podane, osobliwość pokryta testem | **częściowo** | Pokryte testami z podanym źródłem: FDC (`Fdc765Tests`, komentarz „Bochs BIOS”, DOR=0Ch), PIC/PIT/PPI/DMA (testy w `Devices.Pc.Tests`), klawiatura make/break (`PcFloppyAndKeyboardTests`), rozmiary stacji (`PcFloppyImageSizesTests`). Brak testu osobliwości CGA/MDA i brak wejścia z pada hosta (checklista `gamepadJoystickMapping` zostawia to w TODO). |
| **T11.19** PIC 8259, PIT 8253, PPI 8255, DMA 8237 z testami | **zrobione** (wg testów) | `tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests/`: `Pic8259Tests.cs`, `Pit8253Tests.cs`, `Pit8253CycleInvariantTests.cs`, `Ppi8255Tests.cs`, `Dma8237Tests.cs`; projekt: 84 zaliczone. |
| **T11.20** CGA i MDA | **testy przeniesione, zielone** | Tekst CGA w boot-cie (`PcDosBootTests`). Przeniesione z wpf-app i zielone (bez zmian w rdzeniu, bo żaden test nie wykrył błędu): `PcVideoGraphicsTests` (320×200 cztery kolory, 640×200, paleta i intensywność 3D9h, przeplot banków, bramka wideo), `PcVideoText40Tests` (tekst 40 kolumn, także przez porty), tekst 80 kolumn przez port, `MdaTextTests` (atrybuty 00h/01h/07h/70h/87h, start address, wideo wyłączone, rejestr 3B8h). Brak testu osobliwości czasu CGA (wait states), bo model czasu nie jest w jądrze (§4). |

Dodatkowo, z zadania: T11.07 (test boot na prawdziwym ROM-ie z odpowiedzią na polecenie), T11.21 (720K/1.44M z testami zapisu), T11.22 (klawiatura XT, boot DOS z lokalnego obrazu) są zrealizowane w tej sesji i pokryte testami; odhaczenie zostaje po stronie użytkownika.
