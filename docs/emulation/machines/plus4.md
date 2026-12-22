# Commodore Plus/4, C16, C116

**ID:** plus4  
**Moduł:** WpfApp4.Modules.Plus4  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | MOS 7501/8501 (zegar TED: 886724 Hz PAL / 894886 Hz NTSC) |
| Wideo | TED 7360, obraz 384x264 z ramką |
| Audio | TED: 2 głosy (drugi także szum), WinMM 44,1 kHz |
| Modele / profile | plus4-pal, plus4-ntsc, c16-pal, c16-ntsc, c116-pal |
| Formaty nośników | .d64, .prg, .tap, .crt, .bin, .rom, .c1l, .c1h, .c2l, .c2h |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Płyty `plus4`, `c16` i `c116` określają 64 lub 16 KiB RAM.
Preset wybiera regionalny zestaw ROM i zegar. ROM-y 3-plus-1 są opcjonalne dla Plus/4.

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: MOS 7501/8501 (zegar TED: 886724 Hz PAL / 894886 Hz NTSC)
- [x] Wideo: TED 7360, obraz 384x264 z ramką
- [x] Audio: TED: 2 głosy (drugi także szum), WinMM 44,1 kHz
- [x] Modele/profile wymienione w inwentarzu: plus4-pal, plus4-ntsc, c16-pal, c16-ntsc, c116-pal
- [x] Nośniki wymienione w inwentarzu: .d64, .prg, .tap, .crt, .bin, .rom, .c1l, .c1h, .c2l, .c2h

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Brak emulacji procesora stacji 1541 (Exact 1541, turbo, zabezpieczenia, G64); stacja 8 działa na poziomie KERNAL-a.
- RS-232 (ACIA 6551, wirtualny kabel z ustawieniami linii) tylko w profilach Plus/4; port użytkownika 6529 jest w rdzeniu bez UI i MCP.
- RAM stały dla modelu (Plus/4 64 KB, C16 i C116 16 KB); rozszerzenia pamięci C16 nie są dostępne w UI.
- Brak przycisku RESET z przytrzymanym RUN/STOP (wejście do monitora w ten sposób).
- Stan dyskietki, kasety i klawiatury nie trafia do save state; z włożonym kartridżem zapisu stanu nie ma.
- Drukarki na magistrali IEC jak w C64 i VIC-20 (set_expansion printer-*, printer_save, zob. printers.md), na wszystkich profilach Plus/4, C16 i C116: sprawdzone testem na prawdziwym KERNAL-u i w działającej aplikacji (strona PNG z FX-80 na profilu plus4-pal).
- Brak IEmulatorDisplayOptions w tym module: regulacje CRT (set_display) niedostepne.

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
- [x] Lokalizacja PL/EN — gotowe
- [x] Build bez ostrzeżeń i testy — gotowe

### Dodatkowe funkcje

- [x] Zapamiętywanie profilu — gotowe
- [x] Zrzut PNG — gotowe
- [x] Nagrywanie WAV — gotowe
- [x] Filtr fosforu — gotowe
- [x] Regulacja kolorów CRT — gotowe (siła efektu CRT, Color Bleed i Saturation w widoku rasterowym)
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)

