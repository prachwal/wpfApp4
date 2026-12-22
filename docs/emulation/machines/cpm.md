# CP/M

**ID:** cpm  
**Moduł:** WpfApp4.Modules.Cpm  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Zilog Z80 (4 MHz) / Intel 8080 (2 MHz) / Intel 8085 (3 MHz) |
| Wideo | Terminal tekstowy 80x25 (font Spleen) |
| Audio | brak |
| Modele / profile | cpm-z80, cpm-8080, cpm-8085 |
| Formaty nośników | .com |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

CP/M-lite ma CCP/BDOS po stronie hosta; nie bootuje z obrazu dysku ani oryginalnego BIOS-u.
Płyta `cpm` ma 64 KiB RAM. Konfigurator wybiera procesor i zegar 2, 3 lub 4 MHz.
Zmiana konfiguracji jest stosowana przy resecie lub ponownym włączeniu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Zilog Z80 (4 MHz) / Intel 8080 (2 MHz)
- [x] Wideo: Terminal tekstowy 80x25 (font Spleen)
- [x] Audio: brak
- [x] Modele/profile wymienione w inwentarzu: cpm-z80, cpm-8080, cpm-8085
- [x] Nośniki wymienione w inwentarzu: .com

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Brak startu z obrazu dysku CP/M i tablicy skoków BIOS: system (CCP-lite i BDOS) działa po stronie hosta.
- BDOS bez dostępu swobodnego i rozmiaru pliku (funkcje 33-37, 40); program, który ich użyje, jest kończony z komunikatem.
- Terminal bez sekwencji sterujących (ADM-3A/VT100); CCP-lite bez ERA, REN, SAVE; 8080 deasemblowany mnemonikami Z80.
- Drukarka Centronics odbiera BDOS 5 i echo Ctrl+P; CP/M BIOS oraz przekierowanie IOBYTE do LST: nie są zaimplementowane.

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

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)

