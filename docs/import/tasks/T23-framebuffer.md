# T23 · Ekran rastrowy: shadery CRT i demonstracje

- Poziom: trudne
- Zależy od: T00
- Blokada: brak

Braki potwierdzone przeszukaniem kodu wpfApp4 w T00.06; ścieżki źródłowe są w `wpf-app`.
`Visualization/WpfApp.Framebuffer` i `Features/WpfApp.Module.Framebuffer`. wpfApp4 ma własny ekran rastrowy: przenosimy funkcje, nie silnik.

## Funkcje

- [ ] **T23.01** Efekt CRT i filtr ostrego skalowania jako shadery (źródła `.fx` i sposób kompilacji w repo, bez binariów).
- [ ] **T23.02** Tryb pętli odświeżania i limit FPS.
- [ ] **T23.03** Scena przewijanych pasków i demonstracja opóźnionej sceny.

## Zamknięcie

- [ ] **T23.04** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`.
- [ ] **T23.05** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów.
- [ ] **T23.06** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny.
- [ ] **T23.07** (bramka) `import_verify` zielone na końcowym stanie.
- [ ] **T23.08** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00.
- [ ] **T23.09** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`.
