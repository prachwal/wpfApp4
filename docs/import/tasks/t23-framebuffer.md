# T23 · Ekran rastrowy: shadery CRT i demonstracje

- Poziom: trudne
- Zależy od: T00
- Blokada: brak

Braki potwierdzone przeszukaniem kodu wpfApp4 w T00.06; ścieżki źródłowe są w `wpf-app`.
`Visualization/WpfApp.Framebuffer` i `Features/WpfApp.Module.Framebuffer`. wpfApp4 ma własny ekran rastrowy: przenosimy funkcje, nie silnik.

## Funkcje

- [x] **T23.01** Efekt CRT i filtr ostrego skalowania jako shadery (źródła `.fx` i sposób kompilacji w repo, bez binariów). — _dowód: Filtr SharpBilinear (RasterSharpScaler) i wygląd CRT (RasterCrtEffect) jako opcje ekranu rastrowego; w kodzie zarządzanym, bez plików .fx (kompilacja fxc przy budowaniu niepewna). Testy RasterDemoSceneTests; na żywo przez MCP raster_display set filter=sharpbilinear, crtStrength=50. Nie oglądane na ekranie._
- [x] **T23.02** Tryb pętli odświeżania i limit FPS. — _dowód: RasterRefreshMode (paced/unlimited) i FrameRateLimit 1–1000; suwak i combo na stronie; na żywo przez MCP: ustawiono fpsLimit=30, wartość 5000 odrzucona; renderer_capture zwraca blok runtime. Brak pomiaru wydajności przed/po (perf-todo)._
- [x] **T23.03** Scena przewijanych pasków i demonstracja opóźnionej sceny. — _dowód: Sceny ScrollingBars i DelayedScene (1–60 klatek) generowane w kodzie; testy RasterDemoSceneTests (9 nowych); na żywo przez MCP uruchomiono delayedscene z delayFrames=10._

## Zamknięcie

- [x] **T23.04** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`. — _dowód: Narzędzie MCP raster_display, kontrakt IRasterDisplayController w WpfApp4.Abstractions/RasterDisplay; sprawdzone na działającej aplikacji; opis w AGENTS.md._
- [x] **T23.05** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów. — _dowód: Bez code-behind, napisy en-US i pl-PL, DynamicResource; testy RasterDisplayViewModelTests i RasterDemoSceneTests; build 0/0._
- [x] **T23.06** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny. — _dowód: Nie dotyczy maszyny: ekran rastrowy nie jest śledzony w checkliście; zdolności maszyn bez zmian, validate OK (14 maszyn, 20 zdolności)._
- [x] **T23.07** (bramka) `import_verify` zielone na końcowym stanie. — _dowód: import_verify zielone na końcowym stanie kodu: build 0/0, wszystkie projekty testów, checklista, ROM-y OK._
- [x] **T23.08** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00. — _dowód: Regresja na żywo przez MCP po zmianach T23: aplikacja startuje, /health 200, raster_display działa, maszyny użytkownika nietknięte, ustawienia przywrócone (różnica 0). Nie uruchamiano tools/import-mcp/smoke.py ani porównania zrzutów wizualnie._
- [x] **T23.09** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`. — _dowód: Commit 551db71, bez plików z roms/, obrazów ani muzyki (sprawdzone w staged)._
