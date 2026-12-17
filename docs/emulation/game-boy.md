# Nintendo Game Boy / Game Boy Color

## Zakres

Emulator obejmuje monochromatyczny Game Boy (DMG) i natywny Game Boy Color (CGB), wybierane przez profile `dmg` i `cgb`. Moduł akceptuje ROM-y `.gb` oraz `.gbc`. Super Game Boy pozostaje poza zakresem.

## Układy i projekty

- CPU Sharp LR35902: `src/Emulation/WpfApp4.Emu.Cpu.Lr35902`
- Urządzenia DMG/CGB: `src/Emulation/WpfApp4.Emu.Devices.GameBoy`
- Maszyna i mapa pamięci: `src/Emulation/WpfApp4.Emu.Machines.GameBoy`
- Moduł aplikacji: `src/Modules/WpfApp4.Modules.GameBoy`

Każdy blok ma oddzielny dokument projektowy podlinkowany w [głównym planie Game Boya](plans/2026-12-11-game-boy-plan.md): CPU, PPU/LCD, timer, przerwania, APU, OAM DMA, joypad, serial, magistrala/pamięć i kartridż/MBC.

## Stan i ograniczenia

CPU wykonuje legalne opcode'y bazowe i CB, obsługuje debugger, przerwania, HALT/STOP oraz snapshot. Nielegalne opcode'y zachowują się obecnie jak 4-cyklowe NOP-y. Taktowanie urządzeń odbywa się w trakcie dostępu CPU do magistrali, ale modyfikacje rejestrów są atomowe na instrukcję, nie cykl po cyklu.

Boot ROM nie jest wykonywany. Reset ustawia stan, który zostawia boot ROM DMG (Pan Docs, „Power Up Sequence”): rejestry CPU, LCD włączony, `BGP=$FC`, APU włączone, żądanie VBlank i fazę dzielnika `$ABC8` (dobraną do testów `boot_div` i `gbmicrotest`). PPU startuje od linii 0, a nie od dokładnego punktu przekazania sterowania.

OAM DMA zajmuje OAM i tę magistralę, z której czyta (VRAM albo zewnętrzną ROM/RAM); druga magistrala, rejestry i HRAM pozostają dostępne. Odczyt kolidujący z DMA zwraca `$FF`, a sprzęt zwraca przesyłany bajt.

PPU generuje tło, okno i obiekty oraz blokuje VRAM/OAM w odpowiednich trybach. Transfer uwzględnia przewijanie SCX, restart okna i postoje pobierania obiektów według [Pan Docs](https://gbdev.io/pandocs/Rendering.html). Dane kafelka są zapamiętywane na osiem pikseli, a paleta DMG jest odczytywana przy wyjściu piksela. Snapshot zachowuje stan transferu. APU ma cztery kanały DMG oraz stereo; serial działa bez partnera, więc linia wejściowa pozostaje wysoka. Obsługiwane mappery to ROM-only, MBC1, MBC2, MBC3 z RTC oraz MBC5. Dane baterii są zapisywane przy wysunięciu/zwalnianiu sesji do `.sav` z ochroną przed kolizją pliku.

Tryb CGB obejmuje banki VRAM i WRAM, palety RGB555, atrybuty kafelków, GDMA/HDMA oraz przełączanie podwójnej prędkości CPU przez `KEY1` i `STOP`. Szczegóły pierwotnego zakresu DMG opisują [plany bloków](plans/2026-12-11-game-boy-plan.md#projekty-poszczególnych-bloków-dmg).

## Sterowanie

Fizyczny pad korzysta z wybranego slotu i martwej strefy w ustawieniach kontrolera. Mapowanie Game Boya używa profilu celu `nes` z ustawień. Domyślnie D-pad/analogowy drążek steruje kierunkami, przyciski A/B pada odpowiadają A/B Game Boya, `Back` odpowiada `Select`, a `Start` odpowiada `Start`; zapisane zmiany mapowania są respektowane. Zachowano osobne stany pada, klawiatury i zdalnego joysticka, więc zwolnienie jednego źródła nie kasuje pozostałych.

MCP-owy `IEmulatorJoystickController` jest ograniczony do kierunków i `fire` (przycisk A); pełne osiem przycisków dotyczy fizycznego pada.

## Zewnętrzne testowe ROM-y

Uruchomiono 2026-12-12 zbiór [c-sp/game-boy-test-roms](https://github.com/c-sp/game-boy-test-roms) v7.0 (ROM-y poza repozytorium), bez interfejsu aplikacji, tylko testy dotyczące DMG.

| Zestaw | Zaliczone |
| --- | --- |
| Blargg | 31 / 44 |
| Mooneye Test Suite | 57 / 95 |
| Mooneye (fork wilbertpol) | 33 / 99 |
| gbmicrotest | 266 / 513 |
| dmg-acid2 | 1 / 1 |
| Mealybug Tearoom | 0 / 24 |
| age-test-roms | 1 / 11 |
| pozostałe (scribbltests, turtle, little-things, bully, strikethrough, mbc3-tester, same-suite) | 6 / 14 |

Główne braki widoczne w wynikach:

- PPU pobiera dane kafelka w chwili rozpoczęcia jego wyświetlania. Fazy pobierania bajtów, anulowanie pobierania obiektów, zmiany WX po starcie okna i szczególne zachowania sprzętu przy zmianach rejestrów w trakcie linii pozostają przybliżone. Pełna zgodność z Mealybug i Mooneye `acceptance/ppu` wymaga dalszej weryfikacji.
- Testy czasowe wywołań, skoków i startu OAM DMA oraz przeładowania timera nie przechodzą.
- APU: część `dmg_sound` (rejestry po wyłączeniu, wyzwalanie długości, dostęp do wave RAM).
- Sprzętowy błąd OAM nie jest emulowany (`oam_bug`).
- Nie przechodzą `mbc2/bits_ramg`, `mbc2/bits_romb` i `mbc1/multicart_rom_8Mb` (przyczyn nie badano).

Nie sprawdzono: `gambatte`, testów CGB i `rtc3test` (wymaga klawiszy), więc RTC MBC3 nie jest potwierdzone tymi zestawami.

## Testy

- `tests/Emulation/WpfApp4.Emu.Cpu.Lr35902.Tests`
- `tests/Emulation/WpfApp4.Emu.Devices.GameBoy.Tests`
- `tests/Emulation/WpfApp4.Emu.Machines.GameBoy.Tests`
- `tests/Modules/WpfApp4.Modules.GameBoy.Tests`

Testy używają syntetycznych ROM-ów i nie wymagają komercyjnych obrazów.
