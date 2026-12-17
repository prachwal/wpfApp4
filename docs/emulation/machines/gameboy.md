# Nintendo Game Boy / Game Boy Color

**ID:** gameboy  
**Moduł:** WpfApp4.Modules.GameBoy  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Sharp LR35902 (4.19 / 8.39 MHz) |
| Wideo | DMG/CGB PPU/LCD 160x144 |
| Audio | DMG/CGB APU, 4 channels |
| Modele / profile | dmg, cgb |
| Formaty nośników | .gb, .gbc |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Sharp LR35902 (4.19 / 8.39 MHz)
- [x] Wideo: DMG/CGB PPU/LCD 160x144
- [x] Audio: DMG/CGB APU, 4 channels
- [x] Modele/profile wymienione w inwentarzu: dmg, cgb
- [x] Nośniki wymienione w inwentarzu: .gb, .gbc

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

Roadmapa odnotowuje częściowe odwzorowanie timingów CPU/PPU. Tryb CGB obejmuje banki VRAM/WRAM, palety RGB555, atrybuty kafelków, GDMA/HDMA oraz podwójną prędkość CPU (`KEY1` + `STOP`). Szczegóły: [dokumentacja Game Boy](../game-boy.md).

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

## Powiązane materiały

- [Indeks maszyn](README.md)
- [Roadmapa](../machines-roadmap.md)
- [Checklista możliwości](../machine-capabilities-checklist.json)
- [game-boy](../game-boy.md)
