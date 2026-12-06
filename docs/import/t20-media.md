# T20 · Przeglądarka nośników: brakujące funkcje

Zrobione w `src/Modules/WpfApp4.Modules.Media` (plus drobne punkty styku w rdzeniu):

- **T20.01 Partycje MBR 1–4.** Dla obrazu dysku twardego (`HddMediaFormat`) pasek informacji pokazuje wybór partycji (0 = pierwszy wolumen FAT, 1–4 = wpis MBR). Zmiana ponownie otwiera obraz. Listę daje `HddMediaFormat.ReadPartitions`.
- **T20.02 Przeciągnij i upuść.** Attached behavior `FileDropBehavior` (`DropCommand`), bez code-behind; otwiera pierwszy upuszczony plik. Okno wyboru plików nadal tylko przez `FileDialogs.Show`.
- **T20.03 Mapa sektorów.** `Controls/SectorMapControl` (strona, ścieżka, sektor; kolor wg stanu; sektory zaznaczonego wpisu na zielono). Kliknięcie pokazuje stan, właściciela i hex sektora (`FormatHexDump`). Zakładka widoczna dla dysków.
- **T20.04 Oś czasu taśmy.** `Controls/TapeTimelineControl` (szerokość wg czasu, kolor wg rodzaju odcinka). Zakładka widoczna dla taśm; bez odcinków pokazuje komunikat.
- **T20.05 Montaż PRG w C64.** Kontrakt `IEmulatorProgramDiskController` (`EmulatorExtensionContracts.cs`), implementowany przez `EmulatorViewModel` C64: PRG z pamięci trafia na wirtualną dyskietkę w stacji 8 (bez pliku na dysku hosta, więc bez `MediaLocks`). „Zamontuj i uruchom” wpisuje `LOAD"*",8,1` i `RUN`. Moduł Media nie zna modułu C64: szuka maszyny przez `MachineInstances` (`ProgramMountLocator`) po typie implementującym kontrakt.
- **T20.06 MCP.** Kontrakt `IMediaBrowserController` (`WpfApp4.Abstractions/Services/MediaBrowserContracts.cs`), narzędzie `media_browser` (`state`, `open`, `partition`, `select`, `segment`, `sector`, `extract`, `mount_program`, `run_program`). Lista obsługiwanych rozszerzeń jest w odpowiedzi `state.supportedExtensions`, nie w opisie narzędzia.
- **T20.07 Napisy i testy.** Klucze `Media_*` w `Strings.resx` i `Strings.pl.resx`; testy `tests/Modules/WpfApp4.Modules.Media.Tests/MediaBrowserControllerTests.cs`.

Nie zrobione / do sprawdzenia w działającej aplikacji:
- Przeciągnij i upuść, mapa i oś czasu nie są sprawdzone w oknie (brak uruchomienia aplikacji w tej sesji); testowane są ViewModel i kontrakty.
- Wpisanie `LOAD` i `RUN` na prawdziwym C64 nie jest sprawdzone.
- Mapa sektorów rysuje jedną komórkę na sektor; dla dużych dysków (100k+ sektorów) to ograniczenie oznaczone `perf-todo`.
- T20.08 bez zmian: wpis C64 w roadmapie już podaje `.prg` (dyskietka wirtualna), status nie zmienił się.
- T20.09–T20.11 (`import_verify`, `smoke.py`, commity) poza zakresem tego zadania.
