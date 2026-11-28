# T18 · Odtwarzacz muzyki: brakujące formaty i pętla

- Poziom: łatwe, SAP trudne
- Zależy od: T00
- Blokada: brak

Braki potwierdzone przeszukaniem kodu wpfApp4 w T00.06; ścieżki źródłowe są w `wpf-app`.
`Emulation/Music/WpfApp.Emu.Music`: `Ay/AyFormat.cs` (ok. 240 linii), `Sap/SapFormat.cs` (ok. 390 linii).

## Funkcje

- [ ] **T18.01** Czytelny komunikat z powodem dla rozpoznawanych, nieobsługiwanych rozszerzeń (SNDH, MUS, STR, AKS, ASC, SQT, PSC, PT1, STP).
- [ ] **T18.02** Zapętlanie utworu.
- [ ] **T18.03** Format ZXAY `.ay` (Z80 i AY z wpfApp4) z testami na uszkodzonych plikach.
- [ ] **T18.04** Format SAP: najpierw decyzja, czy POKEY z projektu Atari wydzielić do wspólnej biblioteki (bez duplikowania układu).

## Zamknięcie

- [ ] **T18.05** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`.
- [ ] **T18.06** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów.
- [ ] **T18.07** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny.
- [ ] **T18.08** (bramka) `import_verify` zielone na końcowym stanie.
- [ ] **T18.09** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00.
- [ ] **T18.10** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`.

## Dodane w trakcie

- [ ] **T18.11** `MusicFormatRegistry.FindFormat`: wyjątek z jednego `Probe` nie przerywa wyboru formatu.
