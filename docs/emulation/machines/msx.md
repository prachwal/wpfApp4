# MSX1

**ID:** msx  
**Moduł:** WpfApp4.Modules.Msx  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | Zilog Z80 (3.58 MHz) |
| Wideo | TMS9918A VDP |
| Audio | AY-3-8910 PSG |
| Modele / profile | cbios, vg8020-disk, vg8020, cf3300-disk, vg8010 |
| Formaty nośników | .dsk, .img, .rom, .cas |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Domyślny C-BIOS uruchamia się; inne profile BIOS-u nie mają potwierdzonego testu startu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: Zilog Z80 (3.58 MHz)
- [x] Wideo: TMS9918A VDP
- [x] Audio: AY-3-8910 PSG
- [x] Modele/profile wymienione w inwentarzu: cbios, vg8020-disk, vg8020, cf3300-disk, vg8010
- [x] Nośniki wymienione w inwentarzu: .dsk, .img, .rom, .cas

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- Tytuł panelu debuggera wpisany na sztywno po angielsku.
- Centronics: porty 90h/91h sprawdzone na VG-8020 BASIC i C-BIOS; znaki graficzne MSX (nagłówek 01h) nie są mapowane, a BIOS-y innych modeli nie mają jeszcze testu ROM.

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

