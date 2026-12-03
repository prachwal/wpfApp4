# T22 · Obraz kompozytowy Atari, regulacje CRT, drukarka Kaypro

- Poziom: średnie
- Zależy od: T00
- Blokada: brak

Braki potwierdzone przeszukaniem kodu wpfApp4 w T00.06; ścieżki źródłowe są w `wpf-app`.
`Visualization/WpfApp.Display`. W wpfApp4 istnieją `AtariCompositeVideo`, `Atari800Bus.VideoConnection` i `KayproParallelPrinter`.

## Funkcje

- [x] **T22.01** Atari: wybór połączenia wideo (kompozyt, S-Video, RGB). — _dowód: Wybór połączenia wideo Atari (composite/svideo/rgb): ComboBox w widoku, IEmulatorVideoConnection, MCP set_video_connection z enumem z kodu; 3 nowe testy AtariVideoConnectionTests; verify zielone. RGB i S-Video w rdzeniu renderują tak samo (jak w oryginale). Nie sprawdzone w działającej aplikacji._
- [x] **T22.02** Kaypro: wyjście drukarki do pliku wskazanego przez użytkownika. — _dowód: Drukarka Kaypro do pliku (dopisywanie): SetPrinterOutputFile, FileDialogs.Show, MCP printer_file_attach/detach, IEmulatorPrinterFileOutput; testy KayproPrinterFileTests i KayproPrinterFileViewModelTests (24/24 w projekcie); verify zielone. Nie sprawdzone w działającej aplikacji._
- [ ] **T22.03** Regulacje monitora CRT (siła, rozlewanie kolorów, nasycenie PAL/NTSC).

## Zamknięcie

- [ ] **T22.04** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`.
- [ ] **T22.05** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów.
- [ ] **T22.06** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny.
- [ ] **T22.07** (bramka) `import_verify` zielone na końcowym stanie.
- [ ] **T22.08** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00.
- [ ] **T22.09** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`.
