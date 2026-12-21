# Spectravideo SVI-318 / SVI-328 (`svi`)

The Spectravideo SVI-318 and SVI-328 are Z80-based home computers released in 1983.

## Specifications
- **CPU**: Zilog Z80 running at 3.579545 MHz.
- **VDP**: Texas Instruments TMS9918A (256x192 resolution, 16 colors, hardware sprites).
- **PSG**: AY-3-8910 Programmable Sound Generator with 3 channels and noise/envelope generator.
- **Memory**: 32 KB RAM (SVI-318) or 64 KB RAM (SVI-328) with banked ROM / cartridge support.
- **Peripherals**: 8255 PPI supporting dual joysticks and 12-row keyboard matrix scanning.

## Cassette and expansion interfaces

- CAS playback uses the PPI cassette input and motor relay, with pilot, sync and data pulses based on the [MAME SVI format](https://github.com/mamedev/mame/blob/master/src/lib/formats/svi_cas.cpp). The tape position and pulse phase are included in save states.
- Named CAS loading with `CLOAD` was verified with the SVI BIOS in the emulator and through the runtime MCP interface.
- SV-801 provides the WD1793 at ports `30–33`, drive control at `34` and density/side selection at `38`. Raw 40-track SVI images of 172032 or 346112 bytes are supported. The first track on side zero uses 18 × 128-byte sectors, and other tracks use 17 × 256-byte sectors. The SVI-318 profile supplies the low RAM bank with the disk expansion attached.
- SV-802 Centronics uses ports `10–12`. SV-805 RS-232 uses the 8250 at `28–2F`, with a 3.072 MHz UART clock. Both cards can be attached in the expansion panel.
- SV-701 uses an independent 8250 at `20–27` with a 1 MHz clock. Its host connection transfers demodulated bytes. The analog FSK and telephone negotiation are unmodelled. The expansion panel and serial MCP controls expose the modem separately from SV-805.
- SV-806 maps the 6845 registers at `50/51`, bank control at `58`, and 2 KB of video RAM at `F000–F7FF`. A local 4 KB character ROM enables the card. The video selector switches between the VDP and SV-806 monitors. See the [SV-806 plan and references](../plans/peripheral-gaps/svi-80-kolumn.md).
- Disk writes remain in memory until saved. Save states include mounted disk contents and controller registers. ROMs and disk images must be supplied locally.

Hardware references include the [service manual](https://www.rigpix.com/vcomp/spectravideo_svi318-328_service.pdf), [port map](https://www.samdal.com/svports.htm), [memory banking](https://www.samdal.com/svmemorybanks.htm), [SV-805 manual](https://hansotten.file-hunter.com/uploads/files/SVI-805_Rs232UsersManual.pdf) and [disk geometry](https://www.kernelcrash.com/blog/emulating-floppy-drives-on-the-spectravideo-sv-318/2020/08/09/).
The [SV-701 schematic](https://hansotten.file-hunter.com/uploads/files/STM-H_SVI701-805.pdf) documents its UART, clock and telephone control lines.

Cassette recording captures PC5 while PC4 is low and exports mono PCM WAV. The deck plays 8- and 16-bit PCM WAV, including stereo files. Recording and playback positions are included in save states. A local BIOS integration test verifies CSAVE, CLOAD and execution of the recorded program. `scripts/check-svi-tape-mcp.py` verifies WAV mounting and CLOAD through MCP. `send_text` supports letters, digits, spaces, quotes and Enter for BASIC commands. Disk density and interrupt signalling are modelled at the register level. Full boot verification requires a compatible local disk image.
