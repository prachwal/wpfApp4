# Commodore PET

**ID:** pet  
**Moduł:** WpfApp4.Modules.Pet  
**Stan:** obowiązuje; źródła repozytorium.

## Zakres emulacji

| Element | Stan opisany w repo |
|---|---|
| CPU | MOS 6502 (1 MHz) |
| Wideo | 40/80x25, CRTC 6545 w 4000/8000, klatka 640x450 |
| Audio | VIA CB2, WinMM 44,1 kHz |
| Płyty / profile | pet-2001 (8/16/32 KiB), pet-4000 (16/32 KiB), pet-8000 (32/96 KiB), superpet-6809, superpet-6502 |
| Formaty nośników | .d64, .d80, .prg, .tap |

Obecność elementu nie oznacza pełnej zgodności z oryginalnym sprzętem. Szczegóły znanych różnic podano niżej.

## Uruchomienie

Płyty `pet-2001`, `pet-4000` i `pet-8000` mają presety odpowiednio
`pet-2001-8k`/`-16k`/`-32k`, `pet-4000-16k`/`-32k` i `pet-8000-32k`/`-96k`.
Wybór profilu ustawia RAM oraz zestaw ROM. 2001-8k używa BASIC 1, 2001-16k i 32k BASIC 2,
pozostałe BASIC 4. 96 KiB obejmuje 32 KiB pamięci podstawowej i 64 KiB bankowane przez $FFF0.
Stare identyfikatory profili nie są obsługiwane. Nazwy plików ROM zachowują dotychczasowe brzmienie.
SuperPET ma osobną płytę `superpet-sp9000`, zestaw `waterloo` i parametr
`startupCpu` wybierający procesor przy starcie. Zestaw wymaga ROM-ów 8032,
Waterloo i generatora znaków SuperPET.
Mapowanie rozszerzenia 8096 odnosi się do [PET 64K Expansion](https://www.vintagecomputer.net/Commodore/8096/CBMPET64KExpansion.pdf)
oraz [mapy pamięci PET w VICE](https://fossies.org/dox/vice-3.10/petmem_8c_source.html).
Testy lokalnych ROM-ów sprawdzają rozruch i wykonanie prostego wyrażenia BASIC dla każdego presetu.

Brak zgłoszonej ogólnej usterki startu. Nie jest to potwierdzenie pełnej zgodności bootu.

## Elementy sprzętowe obecne w projekcie

- [x] CPU: MOS 6502 (1 MHz)
- [x] Wideo: 40/80x25, CRTC 6545 w 4000/8000, klatka 640x450
- [x] Audio: VIA CB2, WinMM 44,1 kHz
- [x] Modele/profile wymienione w inwentarzu: pet-2001-8k, pet-2001-16k, pet-2001-32k, pet-4000-16k, pet-4000-32k, pet-8000-32k, pet-8000-96k, superpet-6809, superpet-6502
- [x] Nośniki wymienione w inwentarzu: .d64, .d80, .prg, .tap

Zaznaczenie potwierdza, że element został ujęty w modelu projektu. Nie potwierdza pełnej zgodności czasowej ani zachowania każdego urządzenia.

## Ograniczenia, różnice i otwarte weryfikacje

Poniższe wpisy pochodzą z inwentarza platformy. Obejmują braki, wyjątki oraz opis już działających funkcji z ich ograniczeniami.

- SuperPET: bez symboli APL składanych z dwóch znaków; użycia RS-232 przez programy Waterloo nie badano.
- PET nie ma portu joysticka ani złącza kartridży, więc moduł nie wystawia tych kontraktów.
- Stacja IEEE-488 bez emulacji procesora: brak plików REL i komend blokowych; D80 i PRG tylko do odczytu.
- BASIC 1 (2001-8) nie zapisuje na dyskietkę, co odpowiada znanemu błędowi IEEE-488 tego ROM-u.
- Drugi magnetofon i port użytkownika są w rdzeniu, ale bez UI i MCP.
- Drukarki printer-mps801 i printer-mps803 są opcjonalne na IEEE-488, adres 4; profile przybliżają rodzinę 4022/4023/8023 i obsługują zwykły tekst kanału wtórnego 0.
- Stan dyskietki, kasety, klawiatury i trwającej transmisji IEEE-488 nie trafia do save state.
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
- [x] Gamepad/joystick — nie dotyczy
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

