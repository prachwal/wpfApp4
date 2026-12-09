# Pokrycie dokumentacji przez MCP runtime

Macierz porównuje funkcje i obszary opisane w `docs/` z serwerem `wpfapp4-runtime` skonfigurowanym w `.mcp.json`. Źródłem prawdy o narzędziach jest `src/WpfApp4/Services/Mcp/McpServerHostedService.cs` oraz wyspecjalizowane handlery MCP. Serwer działa pod `http://127.0.0.1:51923/mcp`.

## Macierz

| Obszar | Dokumentacja | Pokrycie MCP | Uwagi |
|---|---|---|---|
| Stan aplikacji, okna, UI i logi | [architektura](architecture.md) | Pełne: `app_get_state`, `windows_list`, `window_control`, `ui_inspect_tree`, `ui_interact`, `keyboard_send`, `commands_execute`, `screen_screenshot`, `logs_read` | Widoki i komendy można odkrywać w stanie aplikacji. |
| Maszyny, zasilanie, profile i wejście | [roadmapa maszyn](emulation/machines-roadmap.md), [Apple Lisa](emulation/apple-lisa.md), [Amiga](emulation/amiga.md), [X68000](emulation/x68000.md) | Pełne: `machines_control`, `emulator_control` | Apple Lisa, Amiga i X68000 używają standardowych kontraktów runtime. Amiga udostępnia cyfrowe joysticki portów 1/2 przez `set_joystick` w `emulator_control`; stan trwa do wyczyszczenia przycisków. X68000 ma jeden profil i blokuje krokowanie bez lokalnego IPL ROM. |
| Debugger CPU | [roadmapa maszyn](emulation/machines-roadmap.md) | `emulator_control` (`debug_*`) | `address` przyjmuje liczbę dziesiętną lub tekst taki jak `"$FC0000"`. Limit to `$FFFFFF` dla maszyn 68000, `$0FFFFF` dla Sinclaira QL i `$FFFF` dla dotychczasowych debuggerów 16-bitowych. Odczyt pamięci kończy się na granicy przestrzeni adresowej. |
| Dyski, taśmy, kartridże i Microdrive | dokumenty tematyczne w [emulation](emulation/) | Pełne: `emulator_media`, `media_browser`, `file_dialog` | Operacje są ograniczone do kontrolerów dostępnych dla danej maszyny; Atari ST wystawia pierwszą stację przez wspólny runtime insert/eject, a Mega Drive surowy kartridż tylko do odczytu. Amiga wystawia DF0 i DF1 (`driveIndex` 0/1) jako `disk_insert`, `disk_eject` i `disk_save`, a w odpowiedziach `emulator_media` i `emulator_control` pole `disks` (`IEmulatorDiskDrives`). |
| Drukarki | [drukarki](emulation/printers.md) | Częściowe/warunkowe: `emulator_control` (rozszerzenia, zapis/wyczyszczenie wydruku, plik dla Kaypro), `file_dialog` | Dostępność zależy od magistrali i podłączonego profilu drukarki. |
| Port szeregowy i BBS | [serial-bbs.md](emulation/serial-bbs.md), [Amiga](emulation/amiga.md) | Pełne dla sterowania: `emulator_control` (`serial_*`, `serial_interface`) | Sinclair QL wystawia SER1/SER2, Atari ST port RS-232 przez USART MFP, a X68000 kanał A SCC przez byte-only route, Amiga zaś Paula UART; wszystkie korzystają ze wspólnego panelu i standardowych operacji serial MCP. Paula ma rejestrowy timing, lecz wspólny kabel przenosi tylko bajty, bez bitu dziewiątego; odbiór SER wymaga lokalnego Kickstarta. Dokładny odbiór 8049/QDOS, runtime VT52 Atari i timing/framing SCC X68000 pozostają niezweryfikowane. Połączenia TCP wymagają zgody użytkownika w panelu. MCP jej nie nadaje. |
| NE2000, sieć i bezpieczeństwo | [ne2000.md](emulation/ne2000.md), [network-security-review.md](emulation/network-security-review.md) | Częściowe/warunkowe: `emulator_control` raportuje status; `machine_configure` ma sterować konfiguracją | Zgoda na sieć i wyjątki polityki są ustawiane poza MCP. `machine_configure` nie jest ogłaszane przez `tools/list` (szczegóły niżej). |
| Konfigurator kart PC | [card-resource-layer-design.md](emulation/card-resource-layer-design.md) | Brak publicznego odkrywania: handler `machine_configure` istnieje, ale brak jego schematu w `tools/list` | Standardowy klient MCP nie pozna narzędzia, więc pokrycie nie jest kompletne. |
| Terminal VT100 | kontrakt `ITerminalController` i dokumentacja architektury | Brak publicznego odkrywania: handler `terminal_control` istnieje, ale nie jest zwracany przez `tools/list` | Wymaga dodania schematu narzędzia. |
| Dema układów | [architektura](architecture.md) | Brak publicznego odkrywania: handler `chip_demos` istnieje, ale nie jest zwracany przez `tools/list` | Wymaga dodania schematu narzędzia. |
| Muzyka i AdLib | moduły muzyczne opisane w [architekturze](architecture.md) | Pełne: `music_control`, `adlib_tester` | Wymaga załadowanego modułu Music. |
| Raster Display | `raster_display` w serwerze runtime | Pełne: `raster_display`, `renderer_capture` | Strona demonstracyjna i bezpośredni zrzut framebufferu. |
| Import funkcji | [import/README.md](import/README.md) | Osobny serwer `wpfapp4-import` | To narzędzia procesu migracji (`import_next`, `import_task`, `import_check`, `import_verify`), a nie funkcje aplikacji runtime. |

## Wnioski i prace do wykonania

1. Pokrycie nie jest pełne dla standardowego klienta MCP: `terminal_control`, `chip_demos` i `machine_configure` mają dispatch do handlerów, lecz nie mają wpisów w `tools/list`.
2. Zgody użytkownika dotyczące sieci i folderów hosta są celowo poza sterowaniem MCP; odpowiednie narzędzia mogą raportować stan tylko do odczytu. Dokumentację tych ograniczeń należy zachować przy opisach funkcji.
3. Macierz należy aktualizować przy zmianie schematów narzędzi i kontraktów. Weryfikacja listy narzędzi powinna porównywać zarówno schematy zwrócone przez `tools/list`, jak i nazwy obsługiwane w `tools/call`.
