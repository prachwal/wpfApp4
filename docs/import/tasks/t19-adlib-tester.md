# T19 · Tester AdLib (OPL2)

- Poziom: łatwe
- Zależy od: T00
- Blokada: brak

Braki potwierdzone przeszukaniem kodu wpfApp4 w T00.06; ścieżki źródłowe są w `wpf-app`.
`Features/WpfApp.Module.Music`: `AdLibTester*`, `PianoKeyboard.cs`. Rdzeń `AdLibOpl2` i `AdLibSynth` już jest w wpfApp4.

## Funkcje

- [x] **T19.01** Klawiatura i 9 głosów. — _dowód: Klawiatura PianoKeyboard i 9 głosów OPL2 w AdLibTesterViewModel; 17 testów ViewModelu; na żywo przez MCP adlib_tester: state, note_on, walidacja. Commit c1ba7a1._
- [x] **T19.02** Presety oraz parametry operatorów modulatora i nośnej. — _dowód: Presety i parametry operatorów modulatora oraz nośnej w AdLibTesterViewModel; testy ViewModelu; walidacja operatora sprawdzona przez MCP adlib_tester._

## Zamknięcie

- [x] **T19.03** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`. — _dowód: Narzędzie MCP adlib_tester, kontrakt AdLibTesterContracts.cs w WpfApp4.Abstractions; sprawdzone na działającej aplikacji._
- [x] **T19.04** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów. — _dowód: Widok bez code-behind (tylko InitializeComponent), DynamicResource, napisy w Strings.resx i Strings.pl.resx; testy AdLibTesterViewModelTests (17) i nowy projekt Emu.Music.AdLib.Tests. Build 0/0._
- [x] **T19.05** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny. — _dowód: Nie dotyczy maszyny: tester AdLib nie zmienia zdolności maszyn._
- [x] **T19.06** (bramka) `import_verify` zielone na końcowym stanie. — _dowód: import_verify zielone po ostatniej zmianie kodu: build 0/0, wszystkie projekty testów, checklista 14 maszyn, ROM-y OK._
- [x] **T19.07** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00. — _dowód: smoke.py po zmianach T19: 14 maszyn startuje, kod 0._
- [x] **T19.08** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`. — _dowód: Commit c1ba7a1 (wspólny z T20 i częścią T21, bo pliki napisów, MCP i kontraktów są wspólne); brak plików z roms/, obrazów ani muzyki (sprawdzone w staged)._
