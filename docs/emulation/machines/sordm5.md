# Sord M5 (`sordm5`)

## Overview
Sord M5 (M5) is a microcomputer released by Sord Computer Corporation in 1982. It is powered by a Zilog Z80 CPU running at 3.579545 MHz, equipped with a Texas Instruments TMS9918A VDP and SN76489 PSG audio.

## Technical Specifications
- **CPU**: Zilog Z80 @ 3.579545 MHz
- **Video**: TMS9918A VDP (256×192 pixels, 16 colors, sprite support)
- **Audio**: SN76489 Programmable Sound Generator (PSG)
- **Memory Map**:
  - `0x0000–0x1FFF`: 8 KB BIOS / Monitor ROM
  - `0x2000–0x6FFF`: Cartridge ROM (4/8/16/20 KB)
  - `0x7000–0x7FFF`: 4 KB internal RAM (plus expansion RAM up to 32 KB `0x8000–0xFFFF` in `"sordm5-32k"` or 64 KB RAM mode)
  - Z80 I/O Ports:
    - `0x00–0x03`: Z80 CTC-style timer/counter channels
    - `0x10`: TMS9918A VRAM data read/write
    - `0x11`: TMS9918A control write / status read
    - `0x20`: SN76489 PSG write
    - `0x30–0x37`: Keyboard matrix rows and joystick (`0x37`)
    - `0x40`: Tape / printer status
- **Media Formats**: `.rom`, `.bin`
- **Profiles**: `sordm5`, `sordm5-32k`
