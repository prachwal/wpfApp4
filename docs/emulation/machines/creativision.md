# VTech CreatiVision (`creativision`)

## Overview
VTech CreatiVision is an 8-bit home video game console and computer system released in 1981, powered by a MOS 6502 CPU running at 2.0 MHz, with a Texas Instruments TMS9918A VDP and SN76489 PSG audio.

## Technical Specifications
- **CPU**: MOS 6502 @ 2.0 MHz
- **Video**: TMS9918A VDP (256×192 pixels, 16 colors, sprite support)
- **Audio**: SN76489 Programmable Sound Generator (PSG)
- **Memory Map**:
  - `0x0000–0x03FF`: 1 KB RAM (mirrored through `0x0FFF`)
  - `0x1000–0x1FFF`: PIA 6820 (Ports A/B for joystick/keypad and audio/data bus)
  - `0x2000–0x2FFF`: TMS9918A read registers (`0x2000` data, `0x2001` status)
  - `0x3000–0x3FFF`: TMS9918A write registers (`0x3000` data, `0x3001` control)
  - `0x4000–0xBFFF`: Cartridge ROM (up to 32 KB)
  - `0xF800–0xFFFF`: 2 KB BIOS ROM (mirrored at `0xE000–0xFFFF`)
- **Media Formats**: `.rom`, `.bin`, `.wav` (cassette playback)

## Kaseta

Moduł odtwarza 8- i 16-bitowe pliki PCM WAV. W panelu kasety zamontuj plik i wybierz odtwarzanie. Program gościa steruje silnikiem aktywnym stanem niskim na PA6 PIA i wymienia dane przez PA7. Zapis sygnału można zatrzymać i wyeksportować do mono PCM WAV. Dla WAV stereo źródłem danych jest pierwszy kanał. Stan maszyny przechowuje przebieg sygnału, położenie taśmy i stan odtwarzania oraz zapisu.

Klawiatura korzysta z banków PIA według [MAME](https://github.com/mamedev/mame/blob/master/src/mame/vtech/crvision.cpp). Sesja obsługuje klawisze, modyfikatory i zwalnianie wejścia po utracie fokusu.

W MCP `emulator_media` udostępnia `tape_load`, `tape_play`, `tape_stop`, `tape_rewind`, `tape_eject` i `status`.

## Peryferia wymagające dalszych prac

Pozostają odtwarzanie audio drugiego kanału oraz weryfikacja odczytu oryginalnej kasety i klawiatury z ROM BASIC. Interfejs Serial & Parallel I/O wymaga udokumentowania protokołu przed emulacją. Drukarka, modem i dysk były przewidziane dla interfejsu I/O, lecz ich wydania nie potwierdzono.

Źródła — [inwentarz sprzętu CreatiVision](https://www.madrigaldesign.it/creativemu/hardware.php), [opis modułu i interfejsu](https://www.classic-consoles-center.at/creativision/the-creativision-cassette-storage-module), [sygnały fizycznego złącza kasety](https://www.8bit-homecomputermuseum.at/repair/creativision_datasette_interface/Creativision_datasette_interface.html), [mapa PIA w MAME](https://github.com/mamedev/mame/blob/master/src/mame/vtech/crvision.cpp).
