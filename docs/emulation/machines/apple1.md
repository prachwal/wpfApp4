# Apple I

**ID:** apple1  
**Moduł:** WpfApp4.Modules.Apple1  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | MOS 6502 (1.022727 MHz) |
| Wideo | Tekst 40x24 (Signetics 2513) |
| Audio | brak |
| Modele / profile | apple1-woz, apple1-basic, apple1-minimonitor, apple1-krusader |
| Formaty nośników | .wav, .txt |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Woz Monitor/ACI oraz Krusader są testowane z ROM-ami; Krusader wymaga 16 KB RAM. MiniMonitor jest wbudowany.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: MOS 6502 (1.022727 MHz)
- [x] Wideo: Tekst 40x24 (Signetics 2513)
- [x] Audio: brak
- [x] Modele/profile wymienione w inwentarzu: apple1-woz, apple1-basic, apple1-minimonitor, apple1-krusader
- [x] Nośniki wymienione w inwentarzu: .wav, .txt

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- ACI (C100R, zapis i odczyt taśmy) i Krusader 1.3 sprawdzone na prawdziwych ROM-ach; Krusader wymaga co najmniej 16 KB RAM.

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

Płyta `apple1` ma stały zegar 1 022 727 Hz i wybierane 4, 8, 16, 32 lub 48 KiB RAM.
Parametr `romSet` wybiera Woz, Integer BASIC, MiniMonitor (generowany) lub Krusader.
Pliki użytkownika pozostają w `roms/apple1`; ACI i ROM znaków są opcjonalne.

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)

