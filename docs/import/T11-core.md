# T11 · IBM PC 5150 / XT 5160: rdzeń (etap 1)

Status: **częściowo**. Jądro maszyny i układy działają, boot prawdziwego GLaBIOS przechodzi POST i zgłasza brak dyskietki.
Nie zrobiono: boot do znaku zachęty DOS (brak lokalnej dyskietki 360 KB), karty rozszerzeń, UI i MCP (etap 2).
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
| `test/.../Devices/Fdc765Tests.cs` | `tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests` | testuje `Fdc765` z `WpfApp4.Emu.Devices.C64` (ponownie użyty) |
| `test/.../Machines/PcBiosTests` (Conformance) | `tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests/PcRealBiosTests.cs` | nowy test na prawdziwym GLaBIOS, pomijany bez ROM-u |

### Co już istnieje w wpfApp4 i zostało ponownie użyte (nie powielono)

| Element | Gdzie w wpfApp4 | Uwagi |
|---|---|---|
| Procesor 8088/8086 | `WpfApp4.Emu.Cpu.I8086` (T10) | `Cpu8086(bus, ports, is8088, exactTiming)`; FPU 8087 nie podłączony w etapie 1 |
| FDC 765, `FloppyDrive`, `FloppyFormats` (360K/720K/1.44M), `DskImage`, `RawDiskImage` | `WpfApp4.Emu.Devices.C64/Fdc` | już istnieje; nie kopiowano. Dyskietki PC: `FloppyFormats.IbmPcXt` (160–360K), `IbmPcAt` (720K/1.2M/1.44M) |
| CRTC 6545 (CGA/MDA) | `WpfApp4.Emu.Devices.C64/Crtc/Crtc6545.cs` | już istnieje; wersja w wpfApp4 jest nowsza (cache rejestrów) |
| `ISpeakerSource`, `IPostCodeSource`, `IPortMapped`, `IDevice`, `IBus`, `IPortBus`, `IPcGraphicsDisplay`, `ICgaGraphicsDisplay` | `WpfApp4.Emu.Abstractions` | już są (HostSources.cs identyczne co do treści, różnią się końcami linii) |
| `Machine`, `MachineTiming`, `MachineProfile`, `BuiltMachine`, `ProfileException` | `WpfApp4.Emu.Runtime` | już są |
| Konfiguracja kart i płyt PC (`PcBoards`, `PcCards`, walidator) | `WpfApp4.Emu.Machines.Pc.Configuration` | już są; etap 1 jej nie używa (zostaje na T12/T17) |
| `Music.AdLib` (OPL2) | `WpfApp4.Emu.Music.AdLib` | nie używany w etapie 1 (karta AdLib to T12) |
| `Media.Pc` (FAT12, HDD) | `WpfApp4.Emu.Media.Pc` | nie używany w etapie 1 |

### Pliki różniące się od wpf-app (`import_drift`, nie nadpisywano)

- `WpfApp4.Emu.Devices.C64` (16 różnych): ponownie użyte `Fdc/FloppyDrive.cs`, `Fdc/RawDiskImage.cs`, `Fdc/Wd1793.cs` różnią się od wpf-app; zostawiono wersję wpfApp4.
- `WpfApp4.Emu.Abstractions` (5 różnych), `WpfApp4.Emu.Runtime` (1 różny), `WpfApp4.Emu.Cpu.I8086` (0 różnych): nie zmieniano.
- Żaden współdzielony projekt nie został zmieniony w tym etapie. Jedyna zmiana w plikach wspólnych to dopisanie
  nowych projektów do `WpfApp4.slnx` i wpisy w `docs/architecture.md`.

### Co wpf-app ma, a wpfApp4 jeszcze nie (poza zakresem etapu 1)

`Devices.Hdd` (XT-IDE, 1156 linii), `Devices.Cassette` (981), `Devices.Console` (427, `ConsolePort`), `Machines/Serial`
(222), `Devices.Crtc` (już jest w wpfApp4 jako część `Devices.C64`), `Devices.Pc` `Uart8250`, `ParallelPort`, `Covox`,
`SoundBlaster`, `AdLibOpl2` (w wpfApp4 jest `Music.AdLib`), `Kbc8042`, `Cmos146818`, `CascadedPic8259`, `AtBus`,
`EgaAdapter`, `VgaAdapter`, `McgaAdapter`, `PcGamePort`, `PcSerialMouse`, `PcCom1Binding`, `Pc386Machine`, `PcAtMachine`.

## 2. Pliki ROM (T11.03)

Lokalny katalog: `roms/ibm-pc-5150/` (w repo jest wpisany w `.gitignore` regułą `**/roms/*`; `git status` tych plików nie
pokazuje, `git check-ignore` potwierdza). Kopiowanie nie było potrzebne, bo ROM-y już tam leżały.

| Plik | Rozmiar | CRC32 | Rola | Stan |
|---|---|---|---|---|
| `ibm-pc-5150-glabios.rom` | 8192 B | `D92D7981` | BIOS GLaBIOS 8 KiB (FE000h) | obecny, używany w teście boot |
| `ibm-pc-5150-glabios-emu.rom` | 8192 B | `8D3DB8F5` | wariant GLaBIOS (emulatorowy) | obecny, nieużywany |
| `ibm-pc-5150-original-40k.rom` | 40960 B | – | oryginalny zestaw BASIC + BIOS (F6000h–FFFFFh) | **brak** (w wpf-app jest tylko manifest, bez pliku) |
| `ibm-pc-cassette-basic-32k.rom` | 32768 B | – | IBM Cassette BASIC | **brak** (tylko manifest) |

Licencja: **GLaBIOS jest na GPLv3**. Plików nie dołączono do repo (są w ignorowanym `roms/`); nie dodawać ich do gita.

Obrazy dyskietek DOS (nie ROM-y, nie kopiowano do repo): lokalnie są `E:\emulators\cpu-vibe-011\...\freedos-1.3-boot-144.img`
(1,44 MB) i `E:\emulators\personal-007\assets\dos\freedos-1.4-boot-720k.img` (720 KB). Żaden nie jest 360 KB, więc
dysk XT (`IbmPcXt`) ich nie odczyta. Potrzebna jest dyskietka 360 KB albo tryb napędu AT (zadanie T11.21).

## 3. Testy

| Projekt | Wynik | Uwagi |
|---|---|---|
| `tests/Emulation/WpfApp4.Emu.Devices.Pc.Tests` | 82 zaliczone, 0 pominiętych, 0 niepowodzeń | PIC, PIT, PPI, DMA, głośnik, POST, FDC 765, perf układów |
| `tests/Emulation/WpfApp4.Emu.Machines.Pc.Tests` | 9 zaliczonych, 0 pominiętych, 0 niepowodzeń | pamięć, klawiatura, POST, perf magistrali, **boot GLaBIOS** |

Boot prawdziwego GLaBIOS (`PcRealBiosTests.Boot_ShouldRunPostAndReportNoDisk`, ROM obecny, test wykonany): ekran
`GLaBIOS … RAM [640 KB OK] Video [CGA] … Disk Boot Fail`. Czas: ok. 1 s.

Pominięte z powodu (nie przeniesiono, źródłowe testy zależne od części spoza etapu 1):

- `AllPcProfilesBootTests`: wiele profili (AT, PS/2, 386, EGA, XT-IDE); tylko 5150 w etapie 1.
- `PcMachineTests`, `PcHardwareConfigTests`, `PcConfigBiosTests`, `PcVideoGraphicsTests`, `PcVideoText40Tests`,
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
- Wejście klawiatury: `PcBus.TypeCharacter(byte)` zamiast konsoli. Mapowanie znaków z `wpf-app` zachowane, brak parsowania ESC.
- `PcMachine.Create(profile, bios, hardware)` wymaga BIOS-u (brak `CreateTestBios`). Zegar tylko 4 772 727 Hz.
- `PcHardware` ma `DriveB`, `RamKb`, `ExactTiming`, `MdaAdapter` (zamiast pełnej listy kart).
- Konstruktor `Fdc765` w wpfApp4 nie ma nazwanego parametru `atCompatibleFloppyController`; użyto pozycyjnego `false`.
- Źródłowy kod `PostCodePort`, `Pit8253`, `Ppi8255`, `Dma8237`, `PcSpeaker` nie zmieniony poza przestrzenią nazw.

## 5. Wydajność (AGENTS.md, Emulation Performance)

Oznaczenia `// perf-reviewed 2026-12-02` są w `PcBus`, `Pit8253`, `Ppi8255`. Zmierzone w Release/Debug testu (jedna próba):

- `PcBus.Advance` 10 M taktów: 0 B alokacji, ok. 0,1 ms.
- Maszyna (8088 w HLT + magistrala) 5 M taktów: 0 B na takt (sprawdzane z progiem 4 KiB na wywołanie `Run`), 464 ms,
  ok. 10,8 M taktów/s.
- PIT 8253 i PPI 8255, 10 M taktów: 0 B.

Porównania przed/po nie zrobiono: kod przeniesiono bez zmian w gorących ścieżkach, a PcBus jest nowym, odchudzonym jądrem.

## 6. Następne kroki (poza etapem 1)

1. Boot do `A>`: dyskietka 360 KB (DOS 3.3-like lub FreeDOS 360K) w `roms/ibm-pc-5150/`, lub tryb napędu AT dla 720K/1.44M.
2. Karty (T12): COM/LPT, XT-IDE, AdLib (`Music.AdLib`), SB, Covox, EGA/CGA-kompatybilne karty, konfiguracja (`Pc.Configuration`).
3. Interfejs i MCP (T11.09–T11.15), `emulation-checklist.ps1 new` i wiersz w `machines-roadmap.md` (T11.16) przy wpięciu do aplikacji.
   Do tego czasu maszyna nie jest widoczna w `app_get_state`, więc checklisty nie zmieniano.
4. `import_verify` i `import_check` wykonuje użytkownik.
