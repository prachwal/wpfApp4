# Atari 800 / 800XL

**ID:** atari800  
**Moduł:** WpfApp4.Modules.Atari800  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | MOS 6502 (1.79 MHz) |
| Wideo | ANTIC + GTIA (4:3 CRT) |
| Audio | POKEY (WinMM 44.1 kHz) |
| Modele / profile | atari800xl-ntsc, atari800xl-pal, atari65xe-pal, atari800-altirra, atari800-osb, atari800-osa-pal |
| Formaty nośników | .atr, .car, .rom, .bin |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: MOS 6502 (1.79 MHz)
- [x] Wideo: ANTIC + GTIA (4:3 CRT)
- [x] Audio: POKEY (WinMM 44.1 kHz)
- [x] Modele/profile wymienione w inwentarzu: atari800xl-ntsc, atari800xl-pal, atari65xe-pal, atari800-altirra, atari800-osb, atari800-osa-pal
- [x] Nośniki wymienione w inwentarzu: .atr, .car, .rom, .bin

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Tytuł panelu debuggera wpisany na sztywno po angielsku.
- Obrazy dyskietek .xfd.
- Kaseta .cas (LoadTape zwraca false).
- Komunikat statusu RESET wpisany na sztywno.
- FujiNet (NetSIO): przez systemowe SIO i bajt po bajcie przez POKEY (bajty do SERIN w całości, nie bitami; szybkie SIO niesprawdzone); lokalna D1: działa tylko przez systemowe SIO; z prawdziwym FujiNet-PC sprawdzone tylko CONFIG, dysk z SD do odczytu i HTTP GET przez N: (bez zapisu i TNFS); port UDP (domyślnie 9997) nie zapisuje się z kafelkiem i nie da się go ustawić przez MCP.
- Drukarka tekstowa FX-80 przez SIO $40 (`printer-fx80`) działa w pułapce SIOV; lokalna drukarka ma pierwszeństwo przed FujiNet dla P:. Testy protokołu przechodzą; wydruk z BASIC-u i eksport w działającej aplikacji pozostają do sprawdzenia. Grafika i programy omijające SIOV nie są obsługiwane.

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
- [x] Gamepad/joystick — gotowe
- [x] Audio WinMM i ustawienia — gotowe
- [x] Integracja MCP — gotowe
- [ ] Lokalizacja PL/EN — częściowe
- [x] Build bez ostrzeżeń i testy — gotowe

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — gotowe
- [x] Filtr fosforu — gotowe
- [x] Regulacja kolorów CRT — gotowe
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)

