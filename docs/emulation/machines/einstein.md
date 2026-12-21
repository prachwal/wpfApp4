# Tatung Einstein (einstein)

The Tatung Einstein is a professional Z80-based microcomputer released by Tatung in 1984.

## Specifications
- **CPU**: Zilog Z80 @ 4.0 MHz
- **Memory**: 64 KB RAM standard (expandable to 256 KB in `einstein-256` profile), 8 KB MOS ROM
- **Video**: Texas Instruments TMS9918A VDP (256×192 pixels, 16 colors)
- **Sound**: General Instrument AY-3-8910 Programmable Sound Generator
- **I/O**: Z80 PIO, uPD8251A USART, Z80 CTC, WD1770-compatible floppy status on the shared WD1793 model
- **Profiles**: `einstein` (TC01 64K) and `einstein-256` (256K RAM)

## Peripheral support

- The floppy tile mounts read-only `.dsk` images without resetting the machine. Legacy cartridge state is accepted as disk media.
- The keyboard matrix supports physical keys and paced text input through `emulator_control`, including `{CTRL+BREAK}`. Reading the keyboard status acknowledges its interrupt.
- USART data/control are at `0x10/0x11`; CTC channels are at `0x28–0x2B`. Channels 0 and 1 clock transmit and receive. The serial card connects a host peripheral to the USART.
- TC-01 PIO port A sends bytes to the Centronics printer. The virtual ACK is immediate. The 256K model uses direct nibble ports at 0x30 and 0x32, with STROBE, BUSY and ACK signals timed by the bus.
- PIO port B exposes user input, output and strobe through the bus API. PIO state is included in snapshots. A dedicated user-port panel and interrupt integration remain pending.
- USART framing is represented by character timing. Physical RS-232 voltage levels and external modem signals are not simulated.
- The 256K profile accepts read-only PCM WAV cassette images (8/16-bit, mono/stereo). Playback feeds AY port B bit 7 and the audio mixer. Play, stop, rewind and eject are available in the panel and through `emulator_media`. Tape position is saved in snapshots. The TC-01 profile has no cassette port.

The hardware map and clock wiring follow [MAME's Einstein driver](https://github.com/mamedev/mame/blob/master/src/mame/tatung/einstein.cpp). The serial and printer panels are available in the machine sidebar and through the runtime MCP contracts.
