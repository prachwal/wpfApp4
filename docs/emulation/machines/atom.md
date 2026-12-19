# Acorn Atom (`atom`)

The Acorn Atom emulation module (`WpfApp4.Modules.Atom`) emulates the 1979 Acorn Atom home computer.

## Specifications
- **CPU**: MOS Technology 6502 at 1.0 MHz (`WpfApp4.Emu.Cpu.Mos6502`)
- **Video**: Motorola MC6847 VDG (256×192 ARGB)
- **Sound**: Speaker bit 2 via 8255 PPI Port C
- **RAM / ROM**:
  - Profiles: `"atom"` (32 KB RAM) and `"atom-2k"` (2 KB base RAM)
  - ROM spaces: Utility extension ROM (`0xA000–0xAFFF`), BASIC / Kernel ROM (`0xC000–0xFFFF`)
- **Media**: `.rom`, `.bin`, `.atm` program and ROM files
- **WPF Module**: Fully integrated with standard menu bar, status bar, debuggers, audio, and state saving (`F5`/`F9`).
