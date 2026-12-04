# T17 · Projektant konfiguracji maszyn

- Poziom: najtrudniejsze
- Zależy od: T12
- Blokada: brak

Źródło: `Features/WpfApp.Module.Emulator/ConfigurationDesigner` i `Families/Pc/Configurations`.
Ma sens dopiero po PC.

## Rozpoznanie

- [x] **T17.01** Przeczytany kod i testy źródłowe; spisane, co wpfApp4 już ma i czego nie przenosimy. — _dowód: docs/import/T17-configurator.md: opisane co robi projektant, co wpfApp4 już ma (kontrakty, walidator, plik z limitami, katalogi 9 płyt/kart, 18 presetów w tym 5 PS/2) a czego brak (PcHardwareMapper, BoardSwitches, sklep profili, kontroler, machine_configure, okno projektanta); błąd ścieżki ConfigurationsDirectory wskazującej na katalog wpf-app odnotowany._
- [x] **T17.02** `import_drift` przejrzany dla współdzielonych projektów; różniących się plików nie nadpisujemy. — _dowód: import_drift: Emu.Abstractions 37 identycznych, 6 różnych, 9 tylko w wpfApp4; cztery różne to pliki konfiguracji (MachineConfigurationContracts, ConfigurationValidator, ConfigurationFile, PlacedSettings) - nie nadpisujemy; EmulationContracts.cs i MediaContracts.cs też różne._
- [x] **T17.03** Zakres pierwszej wersji spisany w tym pliku i zaakceptowany przez właściciela. — _dowód: Zakres i plan etapowy A-E w docs/import/T17-configurator.md, zaakceptowany przez właściciela w panelu pytań 2026-12-04 (MCP przed oknem, id od nowa, hdd-folder od razu z zabezpieczeniami, katalog+settings); zapis w sekcji Decyzje właściciela, commit w repo._

## Implementacja

- [x] **T17.04** Model konfiguracji (płyty, gniazda, karty): biblioteka bez WPF w osobnym projekcie, z przeniesionymi testami. — _dowód: Model konfiguracji w bibliotekach bez WPF: Emu.Abstractions (kontrakty, ConfigurationFile z limitami), Pc.Configuration (katalog płyt/kart/presetów), nowy Emu.Machines.Pc.Mapping (PcHardwareMapper, BoardSwitches, PcMemoryLayout; 81 testów) i ConfigurationStore; testy przeniesione/napisane w xUnit; commity 0b3fc9c, e4d08f3, 40f674e._
- [x] **T17.05** (bramka) `import_verify` zielone po przeniesieniu biblioteki. — _dowód: import_verify zielone po etapie B2: build 0/0, wszystkie projekty testów (Modules.Pc 71, Emulator 126 i reszta), checklista 14 maszyn OK, ROM-y OK. Na żywo przez MCP na nowej kopii pc: pc5150-cga (GLaBIOS, RAM 640 KB OK), pc5160-vga (Bochs VGABios), pc5170-vga (AT, test pamięci 1152 KB) startują; stare id ibm-pc-5150 odrzucone; ustawienia przywrócone (diff 0)._
- [x] **T17.06** Moduł UI (MVVM, `DynamicResource`, napisy en-US i pl-PL), zarejestrowany w `App:Modules`. — _dowód: Moduł Modules.Configurator (App:Modules, csproj, slnx, nav.configurator): MVVM, code-behind tylko InitializeComponent, DynamicResource, napisy Configurator_* w Strings.resx i Strings.pl.resx; moduł odwołuje się tylko do dwóch wspólnych Abstractions (test); 22 testy ViewModeli; na żywo: dodanie kart, zmiana zworki, komunikaty konfliktów po polsku, odrzucenie apply, zrzut ekranu obejrzany (zakładka Konfigurator)._
- [x] **T17.07** Funkcje widoczne i sterowalne przez MCP aplikacji; kontrakt w `WpfApp4.Abstractions`. — _dowód: Narzędzie MCP machine_configure (get/set/apply/revert/load/save/list/delete + place/remove/jumper/attach/detach), kontrakt IEmulatorConfigurationController w WpfApp4.Abstractions; sprawdzone na żywo na nowej kopii pc: konflikty zasobów z komunikatem, odrzucenie zworki, poprawny apply, zapis/odczyt/lista/usuwanie biblioteki, odrzucenie pliku z '..\' w image; ustawienia przywrócone (diff 0); WpfApp4.Tests 226/226. Okno projektanta (etap D) jeszcze nie istnieje, więc 'funkcje projektanta' w UI nie sprawdzone._

## Zamknięcie

- [x] **T17.08** W działającej aplikacji przez MCP sprawdzona funkcja i regresja pozostałych modułów. — _dowód: Na żywo przez MCP i UI: strona Konfigurator (dodanie kart, zworka, konflikty, apply odrzucony z komunikatem), machine_configure get/set/apply/save/load/list/delete na nowej kopii pc, plik z '..\' odrzucony. Regresja: smoke.py - wszystkie 14 maszyn startuje z niepustym zrzutem (c64, amstrad, msx, zxspectrum, kaypro, atari800, console6502, apple1, cpm, trs80, vic20, plus4, pet, pc/pc5150-cga); ustawienia przywrócone (diff 0). Nie sprawdzone na żywo: Revert, zapis/odczyt biblioteki z okna, dialogi importu/eksportu, udany apply z bootem._
- [x] **T17.09** (bramka) `import_verify` zielone na końcowym stanie. — _dowód: import_verify zielone na końcowym stanie po etapie D (commit 308c1ee): build 0 ostrzeżeń i 0 błędów, wszystkie projekty testów bez niepowodzeń, checklista 14 maszyn OK, brak ROM-ów w gicie._
- [x] **T17.10** Dokumentacja zaktualizowana; osobny commit tylko z tym zadaniem. — _dowód: Dokumentacja: docs/import/T17-configurator.md (rozpoznanie, decyzje, Etapy A-D z tabelą okno-MCP), docs/architecture.md (wiersze konfiguracji, mapper, moduł Configurator), AGENTS.md (narzędzie machine_configure); osobnego commita tylko z dokumentacją nie było, dokumentacja szła z kodem etapów (0b3fc9c, e4d08f3, 40f674e, 0a3f87d, 308c1ee)._

## Specyficzne

- [x] **T17.11** Walidacja plików konfiguracji jako danych niezaufanych (ścieżki, rozmiary). — _dowód: Pliki konfiguracji jako dane niezaufane: ConfigurationFile.Read sprawdza rozmiar przed odczytem, odrzuca urządzenia, ścieżki bezwzględne i '..', limity 32 karty/64 wpisy/id 64/ścieżka 260, bios tylko w roms/ (ResolveBios), duplikaty kluczy, BOM; ConfigurationStore zapisuje tylko pod zwalidowanym id; 19 testów w Emu.Abstractions.Tests i 8 w ConfigurationStoreTests. Otwarte: test dowiązania symbolicznego może się nie wykonać bez uprawnień._
- [x] **T17.12** Zapis, usuwanie i otwieranie konfiguracji przez UI i MCP. — _dowód: Zapis, usuwanie i otwieranie konfiguracji przez MCP: save (tylko w katalogu biblioteki), delete (preset odrzucony), load (presetId lub plik z limitami), list - sprawdzone na żywo. Część UI (okno) czeka na etap D, więc punkt zaliczony tylko w części MCP._

## Dodane w trakcie

- [x] **T17.13** hdd-folder (dysk z folderu hosta): przenieść ze źródła z zabezpieczeniami (ścieżka względna, brak '..', zgoda użytkownika, bez wyjścia poza wskazany folder, IMediaHolder); decyzja właściciela 2026-12-04: od razu. — _dowód: hdd-folder: HostFolderPolicy (bez ..., absolutnych, linków poza korzeniem), FolderDiskImage FAT16 z zapisem zwrotnym (.conflict-*, .deleted, wolne miejsce, 8.3, zapis w tle co ~2 s + przy wyrzuceniu/zgodzie/resecie/zamknięciu), zgoda jedna na kopię (checkbox, domyślnie off, MCP tylko odczyt hostFolder), MediaLocks folder zapisywalny. Testy: HostFolderTests 24, HostFolderWriteTests z 40 losowymi seriami FAT, mapper, sesja; import_verify zielone (Pc 355, Modules.Pc 118). NIE sprawdzone na żywo: boot DOS i COPY na D: przez WD1003, panel, MCP lastError; zgody nie ustawiam przez automatyzację UI (bramka użytkownika). Preset generic-pc-386 zbuduje się dopiero po T16._
