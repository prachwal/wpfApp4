# Memotech MTX 500 / 512

Memotech MTX 500 and MTX 512 are 8-bit home computers released by Memotech in 1983, based on the Zilog Z80 processor running at 4.0 MHz, featuring the Texas Instruments TMS9918A VDP and SN76489 PSG sound generator.

## Specifications
- **CPU**: Zilog Z80 @ 4.0 MHz
- **Video**: TMS9918A VDP (256×192, 16 colors, hardware sprites)
- **Audio**: SN76489 Programmable Sound Generator (3 square wave channels + 1 noise channel)
- **Memory**: 32 KB RAM (MTX 500) or 64 KB RAM (MTX 512), 24 KB ROM (8 KB OS ROM + 8 KB Paged ROM + 8 KB Assembler/BASIC ROM)
- **I/O**: Keyboard matrix, 2 joystick ports, CTC-style counter/timer channels.

## Implementation in WpfApp4
- Emulation library: `WpfApp4.Emu.Machines.Mtx`
- WPF module: `WpfApp4.Modules.Mtx` (Module ID `"mtx"`, Order 81)
- Profiles: `mtx500` (32 KB RAM) and `mtx512` (64 KB RAM)
