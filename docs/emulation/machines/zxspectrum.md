# ZX Spectrum

**ID:** zxspectrum  
**Moduł:** WpfApp4.Modules.ZxSpectrum  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Zilog Z80 (3.50 / 3.53 / 3.55 / 3.58 MHz) |
| Wideo | ULA (50 Hz, 352x296); Timex SCLD (TS2068 60 Hz) |
| Audio | Beeper 1-bit + AY-3-8912 (128K/+2/+2A/+3/Pentagon/TS2068) |
| Modele / profile | zx48, zx16, zxplus, zx128, zxplus2, zxplus2a, zxplus3, pentagon128, tc2048, ts2068 |
| Formaty nośników | .tap, .tzx, .dsk, .trd, .scl, .sna, .z80, .mdr |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Zilog Z80 (3.50 / 3.53 / 3.55 / 3.58 MHz)
- [x] Wideo: ULA (50 Hz, 352x296); Timex SCLD (TS2068 60 Hz)
- [x] Audio: Beeper 1-bit + AY-3-8912 (128K/+2/+2A/+3/Pentagon/TS2068)
- [x] Modele/profile wymienione w inwentarzu: zx48, zx16, zxplus, zx128, zxplus2, zxplus2a, zxplus3, pentagon128, tc2048, ts2068
- [x] Nośniki wymienione w inwentarzu: .tap, .tzx, .dsk, .trd, .scl, .sna, .z80, .mdr

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Microdrive: UI i MCP obsługują jeden napęd. Natywny `.zxstate` obejmuje stan stronicowania ROM-u, głowic, transmisji i zawartości kartridży. Zapis `.sna` przy aktywnym ROM-ie IF1 jest odrzucany. Lokalny ROM +2 jest testowany przez menu i uruchomienie 128 BASIC.
- Pentagon: UI/MCP obsługuje napęd A. Zapisywalne `.trd` i `.scl` zachowują zmiany przy wysunięciu lub zamknięciu. Zapis `.scl` obejmuje pliki katalogu i ich sektory, pomija usunięte pliki i odtwarza sumę kontrolną. Sektory poza plikami nie są przechowywane w archiwum.
- Timex: hi-res 512 px uśredniany do 256 px; brak kartridży DOCK (.dck) i snapshotów .z80 Timexa.
- Spectranet (16K/48K/+/128K, nie z Interface 1): TCP klient i UDP, bez nasłuchu, DHCP i ping; zmiany flash tylko w pamięci; z poleceń BASIC karty sprawdzone %connect z PRINT # i INPUT #; TNFS niesprawdzony.
- ZX Printer jest dostępna tylko na 16K/48K/+; wolny bieg używa przybliżonej prędkości i nie ma jeszcze porównania z drukarką fizyczną ani referencyjnym emulatorem. Zgodność pozostałych modeli nie została potwierdzona.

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
- [x] Lokalizacja PL/EN — tytuł debuggera, status kasety, etykiety, okna plików i powody dostępności korzystają z zasobów EN/PL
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
- [zx-spectrum-models](../zx-spectrum-models.md)

