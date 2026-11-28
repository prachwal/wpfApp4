# T20 · Przeglądarka nośników: brakujące funkcje

- Poziom: średnie
- Zależy od: T00
- Blokada: brak

Braki potwierdzone przeszukaniem kodu wpfApp4 w T00.06; ścieżki źródłowe są w `wpf-app`.
`Features/WpfApp.Module.Media`. Rdzeń udostępnia już sektory, segmenty taśmy i partycje.

## Funkcje

- [ ] **T20.01** Wybór partycji dysku twardego (MBR 1–4).
- [ ] **T20.02** Przeciągnij i upuść obraz.
- [ ] **T20.03** Mapa sektorów z podglądem i hex wybranego sektora.
- [ ] **T20.04** Oś czasu taśmy.
- [ ] **T20.05** Zamontowanie i uruchomienie programu PRG w emulatorze C64 (przez kontrakt, bez zależności modułu od modułu).

## Zamknięcie

- [ ] **T20.06** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`.
- [ ] **T20.07** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów.
- [ ] **T20.08** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny.
- [ ] **T20.09** (bramka) `import_verify` zielone na końcowym stanie.
- [ ] **T20.10** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00.
- [ ] **T20.11** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`.
