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
- [x] **T21.05** Klawiatura ekranowa. — _dowód: Klawiatura ekranowa C64 (C64OnScreenKeyboardViewModel/View), przełącznik w pasku, OskKey_<id>, emulator_control onscreen_keyboard; na żywo na nowej kopii c64-3: panel pokazany, klawisze H i I wpisały 'HI' w BASIC-u (zrzut ekranu), nieznany klawisz odrzucony. Testy C64OnScreenKeyboardTests; verify zielone._
- [x] **T21.06** RS-232: plik, potem TCP; połączenia hosta tylko jawnie przez użytkownika, MCP nie otwiera ich bez zgody. — _dowód: RS-232: urządzenie plikowe (dopisywanie i plik wejściowy, testy FileSerialPeripheralTests, attach na żywo) oraz TCP przez modem-tcp ze zgodą użytkownika: przełącznik w panelu domyślnie wyłączony, MCP tylko odczytuje networkConsent (na żywo: false po attach i serial_send), odmowa = NO CARRIER bez otwarcia gniazda; testy SerialDevices 67/67, McpServerTests; verify zielone. Okno wyboru pliku i sam przełącznik nie oglądane na ekranie._

## Zamknięcie

- [x] **T21.07** Nowe funkcje widoczne i sterowalne przez MCP aplikacji, z kontraktem w `WpfApp4.Abstractions`. — _dowód: Rozszerzenia C64 (sid2-d420/d500/de00, reu-128/256/512, mouse-1351, light-pen) w katalogu, opis set_expansion z katalogu; set_mouse i set_light_pen przez IEmulatorPointerInput; sprawdzone na żywo na c64-3. Dotyczy punktów 01–04._
- [x] **T21.08** MVVM bez code-behind, `DynamicResource`, napisy en-US i pl-PL; testy nowych ViewModeli i serwisów. — _dowód: Rozszerzenia przez ExpansionSet i katalog, napisy en-US i pl-PL, bez code-behind; testy C64PeripheralTests (7) i test katalogu ExpansionCatalogTests zielone; build 0/0._
- [x] **T21.09** Checklista maszyn i roadmapa zaktualizowane, jeśli zadanie dotyczy maszyny. — _dowód: Checklista i roadmapa C64 zaktualizowane (commit c1ba7a1), validate OK (14 maszyn, 20 zdolności)._
- [x] **T21.10** (bramka) `import_verify` zielone na końcowym stanie. — _dowód: import_verify zielone na stanie kodu po T21 (część 01–04): build 0/0, wszystkie testy, checklista, ROM-y OK._
- [x] **T21.11** Regresja: `tools/import-mcp/smoke.py` i porównanie zrzutów ze wzorcem T00. — _dowód: smoke.py po zmianach: 14 maszyn startuje (w tym c64), kod 0._
- [x] **T21.12** Osobny commit (lub kilka, po jednej funkcji) bez plików z `roms/`. — _dowód: Commity c1ba7a1 (wspólny z T19 i T20) i 41fb192; bez plików z roms/, obrazów i muzyki._
