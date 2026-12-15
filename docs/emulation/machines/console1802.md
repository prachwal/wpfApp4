# CDP1802 Console

**ID:** console1802  
**Moduł:** WpfApp4.Modules.Console1802  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | RCA CDP1802 (1/2/4 MHz) |
| Wideo | Terminal tekstowy 80x25 (font Spleen) |
| Audio | brak |
| Modele / profile | console1802-1mhz, console1802-2mhz, console1802-4mhz |
| Formaty nośników | .bin |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

To maszyna szkoleniowa bez wzorca sprzętowego: boot (baner `READY`), echo wejścia i tłumaczenie CR na CR LF są pokryte testami jednostkowymi ([testy maszyny](../../../tests/Emulation/WpfApp4.Emu.Machines.Console1802.Tests/), [testy modułu](../../../tests/Modules/WpfApp4.Modules.Console1802.Tests/)).

## Elementy sprzętowe obecne w projekcie

- [x] CPU: RCA CDP1802 (rdzeń [WpfApp4.Emu.Cpu.Cdp1802](../../../src/Emulation/WpfApp4.Emu.Cpu.Cdp1802/), warianty AC poza zakresem konsoli)
- [x] Wideo: Terminal tekstowy 80x25 (font Spleen)
- [x] Audio: brak
- [x] Modele/profile wymienione w inwentarzu: console1802-1mhz, console1802-2mhz, console1802-4mhz
- [x] Nośniki wymienione w inwentarzu: .bin

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Konsola pamięciowo mapowana pod `$FF00` (dane) i `$FF01` (status) to koncept dydaktyczny WpfApp4 wypożyczony z Konsoli 6502 — żaden historyczny komputer CDP1802 nie ma takiego portu.
- Po resecie cykl inicjalizacji rdzenia wymusza `X = P = R0 = 0`; dopiero po nim maszyna ustawia `R0 = $F000`, więc firmware startuje bez wektora resetu.
- Pamięć RAM `$0000-$7FFF` jest czysta po każdym cyklu zasilania; firmware ROM pod `$F000` jest generowany w kodzie (bez plików ROM).
- Warianty CDP1804/1805/1806 (rozszerzenia dekodera i licznik) są częścią rdzenia, ale konsola używa tylko modelu bazowego.

## Checklista funkcji aplikacji

To kryteria interfejsu i integracji; nie są miarą zgodności sprzętowej.

### Rdzeń i interfejs

- [x] Włączanie/wyłączanie — gotowe
- [x] Start/pauza/stop — gotowe
- [x] Reset — gotowe
- [x] Tryby prędkości — gotowe
- [x] Telemetria FPS i cykli — gotowe
- [x] Wybór profilu/ROM-u — gotowe
- [x] Skanlines i proporcje obrazu — gotowe
- [x] Klawiatura i pasek poleceń — gotowe
- [x] Gamepad/joystick — nie dotyczy
- [x] Audio WinMM i ustawienia — nie dotyczy
- [x] Integracja MCP — gotowe
- [x] Lokalizacja PL/EN — gotowe
- [x] Build bez ostrzeżeń i testy — gotowe

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — nie dotyczy
- [x] Filtr fosforu — gotowe
- [x] Regulacja kolorów CRT — gotowe
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe (rejestry R0-R15, D, P, X, T, DF, IE, Q przez `Cdp1802Monitor`; deasemblacja `DisassemblerCdp1802`; breakpointy na `R[P]`)

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [RCA CDP1802 — rdzeń](../chips/processors/cdp1802/README.md)
- [Projekt debuggera CDP1802](../specs/2026-12-15-cdp1802-debugger-design.md)
- Asembler testowy: [tools/cdp1802/asm1802.py](../../../tools/cdp1802/asm1802.py) (Python, zestaw bazowy; źródła i binarki programów przykładowych w [fixtures/asm](../../../tests/Emulation/WpfApp4.Emu.Machines.Console1802.Tests/fixtures/asm/) regeneruje się nim jednym poleceniem)
