# Acorn BBC Micro Model B (`bbcmicro`)

Acorn BBC Micro Model A / Model B are 8-bit home computers released by Acorn Computers in 1981, based on the MOS Technology 6502 running at 2.0 MHz with a Motorola 6845/6545 CRTC, Acorn Video ULA, dual 6522 VIAs, and Texas Instruments SN76489 PSG.

## Specifications
- **CPU**: MOS 6502 @ 2.0 MHz (`WpfApp4.Emu.Cpu.Mos6502`)
- **Video**: `Crtc6545` + `BbcVideoUla` (640×256 ARGB, 1/2/4-bpp graphics modes & Mode 7 40×25 Teletext)
- **Audio**: `Sn76489Psg` clocked via System VIA IC32 latch
- **Memory**: 32 KB RAM (`bbc-b`) or 16 KB RAM (`bbc-a`), 16 KB OS ROM (`0xC000–0xFBFF` / `0xFF00–0xFFFF`), 16×16 KB Paged Sideways ROM (`0x8000–0xBFFF` via `0xFE30`)
- **I/O (SHEILA `0xFE00–0xFEFF`)**: CRTC (`0xFE00`), Video ULA (`0xFE20–0xFE21`), ROMSEL (`0xFE30`), System VIA (`0xFE40`), User VIA (`0xFE60`), WD1793 FDC (`0xFE80–0xFE87`), ADC (`0xFEC0`)
- **Media**: Sideways ROMs (`.rom`, `.bin`), floppy disks (`.ssd`, `.dsd`), UEF cassette (`.uef`)

## Implementation in WpfApp4
- Emulation library: `WpfApp4.Emu.Machines.BbcMicro`
- WPF module: `WpfApp4.Modules.BbcMicro` (Module ID `"bbcmicro"`, Order 82)
- Profiles: `bbc-b` (32 KB RAM) and `bbc-a` (16 KB RAM)

## Peripherals

- The 6850 ACIA at `0xFE08/0xFE09` connects through the Serial ULA at `0xFE10`. Bit 6 selects RS-423; cassette reception uses UEF timing with the motor enabled.
- UEF supports data blocks `0100`, defined formats `0104`, carrier `0110/0111`, gap `0112` and baud rate `0117`. Cassette recording saves UEF or WAV. UEF preserves transmitted bytes and timed carrier periods, and ACIA transmit readiness is timed. Unsupported blocks are rejected.
- User VIA port A and CA2 drive the Centronics printer, with an immediate CA1 acknowledgement. The disk interface supports two read-only DFS images, with a 64 µs single-density byte interval and NMI signalling.
- The sidebar exposes cassette controls, printer and serial devices. Runtime MCP contracts expose the corresponding controls.
- Machine snapshots preserve the keyboard matrix and queued text, including the active key and its remaining hold or release time. Older snapshots clear pending keys.

The [Acorn BBC Micro advanced user guide](https://www.bbcbasic.co.uk/bbcwin/manual/bbcuserguide.html) and [UEF format documentation](https://electrem.emuunlim.com/UEFSpecs.htm) describe the hardware and tape format.
