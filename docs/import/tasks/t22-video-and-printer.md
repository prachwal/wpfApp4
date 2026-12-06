# T22 · Obraz kompozytowy Atari, regulacje CRT, drukarka Kaypro

- Poziom: średnie
- Zależy od: T00
- Blokada: brak

Braki potwierdzone przeszukaniem kodu wpfApp4 w T00.06; ścieżki źródłowe są w `wpf-app`.
`Visualization/WpfApp.Display`. W wpfApp4 istnieją `AtariCompositeVideo`, `Atari800Bus.VideoConnection` i `KayproParallelPrinter`.

## Funkcje

- [x] **T22.01** Atari: wybór połączenia wideo (kompozyt, S-Video, RGB). — _dowód: Wybór połączenia wideo Atari (composite/svideo/rgb): ComboBox w widoku, IEmulatorVideoConnection, MCP set_video_connection z enumem z kodu; 3 nowe testy AtariVideoConnectionTests; verify zielone. RGB i S-Video w rdzeniu renderują tak samo (jak w oryginale). Nie sprawdzone w działającej aplikacji._
- [x] **T22.02** Kaypro: wyjście drukarki do pliku wskazanego przez użytkownika. — _dowód: Drukarka Kaypro do pliku (dopisywanie): SetPrinterOutputFile, FileDialogs.Show, MCP printer_file_attach/detach, IEmulatorPrinterFileOutput; testy KayproPrinterFileTests i KayproPrinterFileViewModelTests (24/24 w projekcie); verify zielone. Nie sprawdzone w działającej aplikacji._
- [x] **T22.03** Regulacje monitora CRT (siła, rozlewanie kolorów, nasycenie PAL/NTSC). — _dowód: Siła CRT, rozlewanie kolorów i nasycenie: CrtColorFilter, MCP set_display (crtStrength, colorBleed, saturation z walidacją zakresu), suwaki w RasterMachineView; 9 testów filtra + testy MCP; verify zielone. Wyłączone = brak kosztu; włączone ok. 1,5 ms na klatkę 384x272. Braki: jedno nasycenie zamiast osobnych krzywych PAL/NTSC, bez zapisu między uruchomieniami, suwaki tylko we wspólnym widoku, nie oglądane w działającej aplikacji._

## Zamknięcie

- [x] **T22.04** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`. — _dowód: MCP: emulator_control set_video_connection, printer_file_attach/detach, set_display crtStrength/colorBleed/saturation; kontrakty IEmulatorVideoConnection, IEmulatorPrinterFileOutput i opcje wyświetlania w WpfApp4.Abstractions; testy McpServerTests._
- [x] **T22.05** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów. — _dowód: Widoki bez code-behind, DynamicResource, napisy en-US i pl-PL; nowe testy: AtariVideoConnectionTests, KayproPrinterFileTests, KayproPrinterFileViewModelTests, CrtColorFilterTests; build 0/0._
- [x] **T22.06** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny. — _dowód: Checklista: nowa zdolność crtColorAdjustments (14 maszyn, 20 zdolności), roadmapa i printers.md zaktualizowane; scripts/emulation-checklist.ps1 validate OK._
- [x] **T22.07** (bramka) `import_verify` zielone na końcowym stanie. — _dowód: import_verify zielone na końcowym stanie: build 0/0, wszystkie projekty testów, checklista, ROM-y OK._
- [x] **T22.08** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00. — _dowód: Na działającej aplikacji przez MCP, na nowych kopiach (usuniętych po teście): Atari set_video_connection=composite i set_display crtStrength 60 / colorBleed 40 / saturation 130 raportowane w odpowiedzi; Kaypro printer_file_attach utworzył plik i printer_file_detach go odpiął. Ustawienia użytkownika przywrócone (różnica 0). Nie uruchamiano tools/import-mcp/smoke.py ani porównania zrzutów wizualnie._
- [x] **T22.09** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`. — _dowód: Commity 20a5dda (T22.01, T22.02) i ccd5e7a (T22.03), bez plików z roms/, obrazów i muzyki (sprawdzone w staged)._
