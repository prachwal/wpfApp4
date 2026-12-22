# 6502 Console

**ID:** console6502  
**Moduł:** WpfApp4.Modules.Console6502  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | MOS 6502 (1/2/4 MHz) |
| Wideo | Terminal tekstowy 80x25 (font Spleen) |
| Audio | brak |
| Modele / profile | console6502-1mhz, console6502-2mhz, console6502-4mhz |
| Formaty nośników | .bin |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: MOS 6502 (1/2/4 MHz)
- [x] Wideo: Terminal tekstowy 80x25 (font Spleen)
- [x] Audio: brak
- [x] Modele/profile wymienione w inwentarzu: console6502-1mhz, console6502-2mhz, console6502-4mhz
- [x] Nośniki wymienione w inwentarzu: .bin

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

Repo nie rejestruje luki specyficznej dla platformy; pełny audyt zgodności pozostaje nieustalony.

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
- [x] Debugger CPU/RAM — gotowe

## Konfiguracja płyty

Płyta `console6502` ma 32 KiB RAM i generowane firmware. Presety wybierają zegar CPU 1, 2 lub 4 MHz.

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)

