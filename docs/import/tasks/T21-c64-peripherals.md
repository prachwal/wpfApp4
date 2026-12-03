# T21 · C64: peryferia, które mają już rdzeń

- Poziom: średnie
- Zależy od: T00
- Blokada: brak

Braki potwierdzone przeszukaniem kodu wpfApp4 w T00.06; ścieżki źródłowe są w `wpf-app`.
`src/Features/WpfApp.Module.Emulator`. W wpfApp4 istnieją `C64Mouse1351`, `ReuCartridge`, parametry drugiego SID-a, `Rs232Uart` i kontrakty pióra świetlnego; brakuje UI i MCP.

## Funkcje, po jednej

- [x] **T21.01** Drugi SID z wyborem adresu. — _dowód: Drugi SID pod adresami d420, d500 i de00 (C64Expansions); na żywo przez MCP sid2-d420 podłączony na nowej kopii c64-3; testy C64PeripheralTests._
- [x] **T21.02** REU z wyborem rozmiaru. — _dowód: REU 128, 256 i 512 KB; na żywo reu-256 podłączone przez MCP; zapis stanu odrzucany z REU; testy C64PeripheralTests._
- [x] **T21.03** Mysz 1351. — _dowód: Mysz 1351 (mouse-1351) i akcja MCP set_mouse przez IEmulatorPointerInput; na żywo podłączona na c64-3; testy C64PeripheralTests._
- [x] **T21.04** Pióro świetlne. — _dowód: Pióro świetlne (light-pen) i akcja MCP set_light_pen; na żywo odmowa gdy port 1 zajęty (zgodnie ze sprzętem); testy C64PeripheralTests._
- [ ] **T21.05** Klawiatura ekranowa.
- [ ] **T21.06** RS-232: plik, potem TCP; połączenia hosta tylko jawnie przez użytkownika, MCP nie otwiera ich bez zgody.

## Zamknięcie

- [ ] **T21.07** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`.
- [ ] **T21.08** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów.
- [ ] **T21.09** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny.
- [ ] **T21.10** (bramka) `import_verify` zielone na końcowym stanie.
- [ ] **T21.11** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00.
- [ ] **T21.12** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`.
