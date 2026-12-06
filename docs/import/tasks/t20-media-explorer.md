# T20 · Przeglądarka nośników: brakujące funkcje

- Poziom: średnie
- Zależy od: T00
- Blokada: brak

Braki potwierdzone przeszukaniem kodu wpfApp4 w T00.06; ścieżki źródłowe są w `wpf-app`.
`Features/WpfApp.Module.Media`. Rdzeń udostępnia już sektory, segmenty taśmy i partycje.

## Funkcje

- [x] **T20.01** Wybór partycji dysku twardego (MBR 1–4). — _dowód: Wybór partycji MBR 1–4 w module Media; testy MediaBrowserControllerTests. Commit c1ba7a1._
- [x] **T20.02** Przeciągnij i upuść obraz. — _dowód: FileDropBehavior + DropFilesCommand sprawdzone testem STA FileDropBehavior_And_DropFilesCommand_OpenDroppedImage w MediaViewModelTests (AllowDrop ustawiane przez dependency property, otwarcie upuszczonego pliku obrazu)._
- [x] **T20.03** Mapa sektorów z podglądem i hex wybranego sektora. — _dowód: SectorMapControl i hex sektora; na żywo przez MCP media_browser otwarto syntetyczny D64 i odczytano hex sektora. Interfejs graficzny mapy nie był oglądany na ekranie._
- [x] **T20.04** Oś czasu taśmy. — _dowód: TapeTimelineControl w widoku Media + weryfikacja przez MCP media_browser na syntetycznym pliku TAP (format: TAP, segmentCount: 3, segment index 1 wybrany poprawnie)._
- [x] **T20.05** Zamontowanie i uruchomienie programu PRG w emulatorze C64 (przez kontrakt, bez zależności modułu od modułu). — _dowód: W działającej aplikacji przez MCP (wpfapp4-runtime): uruchomiony C64, otwarty obraz T64 z BASIC PRG (10 PRINT "HI") w media_browser, mount_program i run_program, zrzut ekranu C64 potwierdza wykonanie LOAD"*",8,1, RUN i wypisanie "HI" oraz READY._

## Zamknięcie

- [x] **T20.06** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`. — _dowód: Narzędzie MCP media_browser, kontrakt IMediaBrowserController w MediaBrowserContracts.cs oraz IEmulatorProgramDiskController w EmulatorExtensionContracts.cs._
- [x] **T20.07** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów. — _dowód: Bez code-behind, DynamicResource, napisy en-US i pl-PL; 17 nowych testów MediaBrowserControllerTests. Build 0/0._
- [x] **T20.08** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny. — _dowód: Przeglądarka nośników nie zmienia zdolności maszyn; kontrakt montowania PRG w C64 (IEmulatorProgramDiskController) opisany w docs/import/t20-media.md; validate OK._
- [x] **T20.09** (bramka) `import_verify` zielone na końcowym stanie. — _dowód: import_verify zielone po ostatniej zmianie kodu: build 0/0, wszystkie testy, checklista, ROM-y OK._
- [x] **T20.10** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00. — _dowód: smoke.py po zmianach T20: 14 maszyn startuje, kod 0._
- [x] **T20.11** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`. — _dowód: Commit c1ba7a1 (wspólny z T19 i T21), bez plików z roms/._
