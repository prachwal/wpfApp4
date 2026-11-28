# T19 · Tester AdLib (OPL2)

- Poziom: łatwe
- Zależy od: T00
- Blokada: brak

Braki potwierdzone przeszukaniem kodu wpfApp4 w T00.06; ścieżki źródłowe są w `wpf-app`.
`Features/WpfApp.Module.Music`: `AdLibTester*`, `PianoKeyboard.cs`. Rdzeń `AdLibOpl2` i `AdLibSynth` już jest w wpfApp4.

## Funkcje

- [ ] **T19.01** Klawiatura i 9 głosów.
- [ ] **T19.02** Presety oraz parametry operatorów modulatora i nośnej.

## Zamknięcie

- [ ] **T19.03** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`.
- [ ] **T19.04** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów.
- [ ] **T19.05** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny.
- [ ] **T19.06** (bramka) `import_verify` zielone na końcowym stanie.
- [ ] **T19.07** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00.
- [ ] **T19.08** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`.
