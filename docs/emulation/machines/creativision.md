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
- **Media Formats**: `.rom`, `.bin`

## Peryferia wymagające dalszych prac

Udokumentowano moduł kasety oraz interfejs Serial & Parallel I/O. Mapa sygnałów PIA wskazuje PA6 jako sterowanie silnikiem i PA7 jako dane kasety. Obecny moduł WPF nie udostępnia obsługi kasety ani portu szeregowego. Przed implementacją trzeba potwierdzić format i czasowanie danych, protokół interfejsu oraz dostępność programu testowego. Drukarka, modem i dysk były przewidziane dla interfejsu I/O, lecz ich wydania nie potwierdzono.

Źródła — [inwentarz sprzętu CreatiVision](https://www.madrigaldesign.it/creativemu/hardware.php), [opis modułu i interfejsu](https://www.classic-consoles-center.at/creativision/the-creativision-cassette-storage-module), [mapa PIA w MAME](https://github.com/mamedev/mame/blob/master/src/mame/vtech/crvision.cpp).
