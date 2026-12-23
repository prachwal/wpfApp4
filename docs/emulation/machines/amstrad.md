# Amstrad CPC

**ID:** amstrad  
**Moduł:** WpfApp4.Modules.Amstrad  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Zilog Z80 (4 MHz) |
| Wideo | CRTC 6845 + Gate Array |
| Audio | AY-3-8912 PSG |
| Modele / profile | cpc464, cpc6128 |
| Formaty nośników | .dsk, .cdt, .wav |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Zilog Z80 (4 MHz)
- [x] Wideo: CRTC 6845 + Gate Array
- [x] Audio: AY-3-8912 PSG
- [x] Modele/profile wymienione w inwentarzu: cpc464, cpc6128
- [x] Nośniki wymienione w inwentarzu: .dsk, .cdt, .wav

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Centronics CPC przesyła 7-bitowe znaki; emulacja pomija D7 i nie stosuje tablicy translacji znaków firmware'u. Profile FX-80/FX-100 są przybliżeniami, bez porównania z fizyczną drukarką.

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
- [x] Regulacja kolorów CRT — gotowe
- [x] Save states F5/F9 — gotowe
- [x] Debugger CPU/RAM — gotowe

## Wejście i podgląd MCP

`emulator_control` zwraca `display.mode` z bieżących wymiarów CRTC i trybu Gate Array. `screen_text` rozpoznaje standardowe znaki blokowe i liniowe, a nierozpoznane bitmapy przybliża siatką 2×4 punktów Braille'a. Podgląd nie zachowuje kolorów ani pełnej rozdzielczości grafiki. Tablica znaków blokowych pochodzi z [zestawu CPC](https://en.wikipedia.org/wiki/Amstrad_CPC_character_set).

Po włożeniu obrazu `set_expansion` z `drive-a-write` lub `drive-b-write` zmienia ochronę zapisu bez resetu. Sesja udostępnia dwa napędy przy obecnym kontrolerze. Zapis dotyczy wskazanego pliku i podlega blokadom nośników.

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)

