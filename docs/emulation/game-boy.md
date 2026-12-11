# Nintendo Game Boy DMG

## Zakres

Emulator obejmuje monochromatyczny Game Boy (DMG). Nie emuluje natywnego CGB ani Super Game Boy. Moduł akceptuje ROM-y `.gb` oraz `.gbc`, przy czym obrazy `.gbc` uruchamia w trybie DMG.

## Układy i projekty

- CPU Sharp LR35902: `src/Emulation/WpfApp4.Emu.Cpu.Lr35902`
- Urządzenia DMG: `src/Emulation/WpfApp4.Emu.Devices.GameBoy`
- Maszyna i mapa pamięci: `src/Emulation/WpfApp4.Emu.Machines.GameBoy`
- Moduł aplikacji: `src/Modules/WpfApp4.Modules.GameBoy`

Każdy blok ma oddzielny dokument projektowy podlinkowany w [głównym planie Game Boya](plans/2026-12-11-game-boy-plan.md): CPU, PPU/LCD, timer, przerwania, APU, OAM DMA, joypad, serial, magistrala/pamięć i kartridż/MBC.

## Stan i ograniczenia

CPU wykonuje legalne opcode'y bazowe i CB, obsługuje debugger, przerwania, HALT/STOP oraz snapshot. Nielegalne opcode'y zachowują się obecnie jak 4-cyklowe NOP-y. Taktowanie urządzeń odbywa się w trakcie dostępu CPU do magistrali, ale modyfikacje rejestrów są atomowe na instrukcję, nie cykl po cyklu.

PPU generuje background, window i sprites oraz blokuje VRAM/OAM w podstawowych trybach. Transfer korzysta ze stałego czasu bazowego i kary za SCX; brak kar FIFO dla window/obiektów ogranicza zgodność czasową. APU ma cztery kanały DMG oraz stereo; serial działa bez partnera, więc linia wejściowa pozostaje wysoka. Obsługiwane mappery to ROM-only, MBC1, MBC2, MBC3 z RTC oraz MBC5. Dane baterii są zapisywane przy wysunięciu/zwalnianiu sesji do `.sav` z ochroną przed kolizją pliku.

Nie uruchomiono zewnętrznych zestawów Mooneye, Blargg ani dmg-acid2. Dokładne ograniczenia implementacyjne i testy są opisane w [planach bloków](plans/2026-12-11-game-boy-plan.md#projekty-poszczególnych-bloków-dmg). CGB pozostaje osobnym przyszłym zakresem.

## Testy

- `tests/Emulation/WpfApp4.Emu.Cpu.Lr35902.Tests`
- `tests/Emulation/WpfApp4.Emu.Devices.GameBoy.Tests`
- `tests/Emulation/WpfApp4.Emu.Machines.GameBoy.Tests`
- `tests/Modules/WpfApp4.Modules.GameBoy.Tests`

Testy używają syntetycznych ROM-ów i nie wymagają komercyjnych obrazów.
