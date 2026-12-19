# Acorn BBC Micro Model B (`bbcmicro`)

Acorn BBC Micro Model A / Model B are 8-bit home computers released by Acorn Computers in 1981, based on the MOS Technology 6502 running at 2.0 MHz with a Motorola 6845/6545 CRTC, Acorn Video ULA, dual 6522 VIAs, and Texas Instruments SN76489 PSG.

## Specifications
- **CPU**: MOS 6502 @ 2.0 MHz (`WpfApp4.Emu.Cpu.Mos6502`)
- **Video**: `Crtc6545` + `BbcVideoUla` (640×256 ARGB, 1/2/4-bpp graphics modes & Mode 7 40×25 Teletext)
- **Audio**: `Sn76489Psg` clocked via System VIA IC32 latch
- **Memory**: 32 KB RAM (`bbc-b`) or 16 KB RAM (`bbc-a`), 16 KB OS ROM (`0xC000–0xFBFF` / `0xFF00–0xFFFF`), 16×16 KB Paged Sideways ROM (`0x8000–0xBFFF` via `0xFE30`)
- **I/O (SHEILA `0xFE00–0xFEFF`)**: CRTC (`0xFE00`), Video ULA (`0xFE20–0xFE21`), ROMSEL (`0xFE30`), System VIA (`0xFE40`), User VIA (`0xFE60`), WD1793 FDC (`0xFE80–0xFE87`), ADC (`0xFEC0`)
- **Media**: Sideways ROMs (`.rom`, `.bin`), Floppy Disks (`.ssd`, `.dsd`)

## Implementation in WpfApp4
- Emulation library: `WpfApp4.Emu.Machines.BbcMicro`
- WPF module: `WpfApp4.Modules.BbcMicro` (Module ID `"bbcmicro"`, Order 82)
- Profiles: `bbc-b` (32 KB RAM) and `bbc-a` (16 KB RAM)
