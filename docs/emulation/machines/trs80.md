# TRS-80 Model I

**ID:** trs80  
**Moduł:** WpfApp4.Modules.Trs80  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Zilog Z80 (1.7734 MHz) |
| Wideo | Tekst 64x16 / 32x16, grafika blokowa 2x3 |
| Audio | przybliżony PCM mono 44,1 kHz z wyjścia kasety portu `$FF`, przez WinMM i ustawienia wyjścia audio |
| Modele / profile | trs80-level2, trs80-demo |
| Formaty nośników | .wav, .dsk, .dmk |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Level II 1.2/1.3 oraz NEWDOS/80 są zweryfikowane; Level II 1.4 nie jest obsługiwany.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Zilog Z80 (1.7734 MHz)
- [x] Wideo: Tekst 64x16 / 32x16, grafika blokowa 2x3
- [x] Audio: port `$FF` generuje przybliżone poziomy PCM; wyjście WinMM respektuje urządzenie, głośność i wyciszenie z ustawień
- [x] Modele/profile wymienione w inwentarzu: trs80-level2, trs80-demo
- [x] Nośniki wymienione w inwentarzu: .wav, .dsk, .dmk

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Poziomy PCM portu `$FF` odwzorowują istniejące wartości zapisu kasetowego (`$C0`, `$40`, `$80`) jako przybliżoną amplitudę, nie pomiar sprzętowy; gra może emitować dźwięk bez włożonej kasety. Nagrywanie WAV z wyjścia dźwięku pozostaje poza zakresem.
- Sprawdzone ROM-y Level II 1.3 i 1.2; wariant 1.4 wymaga przeróbki na małe litery (8-bitowa pamięć wideo) i nie jest obsługiwany.
- Dyski: stacje 0-3 w Expansion Interface (interfejs i każdą stację można dodać lub usunąć, co restartuje maszynę; bez interfejsu brak stacji, zegara 40 Hz i najwyżej 16 KB RAM), tylko jednostronne, JV1 35/40/80 ścieżek i DMK tylko do odczytu; sprawdzony NEWDOS/80 w stacji 0 i 1 (DMK i TRSDOS bez prawdziwych obrazów); testowy obraz NEWDOS/80 ma opcję systemową AN=1, więc samo DIR czyta stację 1; MCP podaje jako MountedDiskPath tylko stację 0, pozostałe widać w nazwach rozszerzeń; stan kontrolera dysku, stacji i dysków nie trafia do save state.
- Brak kaset .cas, opcji zegara 2x i generatora bez zestawu małych liter.
- Drukarka Centronics przez $37E8 jest dostępna tylko z Expansion Interface; zweryfikowano LPRINT na Level II 1.3, a zgodność pozostałych programów i odmian EI nie była mierzona.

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
- [x] Audio WinMM i ustawienia — urządzenie, głośność i wyciszenie są pobierane z `UserSettings`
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

Płyta `trs80-model-1` udostępnia 4, 16, 32 lub 48 KiB RAM i zegar 1 773 400 Hz.
`romSet` wybiera lokalny Level II albo wbudowane demo. Bez Expansion Interface dostępne jest najwyżej 16 KiB RAM.

## Kolejka klawiatury

Klawisz z kolejki pozostaje wciśnięty do odczytu jego wiersza przez procesor. Pozwala to wpisać tekst zaraz po odpowiedzi na pytanie o pamięć, gdy BASIC sprawdza RAM. Bezpośrednie klawisze macierzy zachowują dotychczasowe działanie.

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)

