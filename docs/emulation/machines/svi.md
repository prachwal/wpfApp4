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
- Disk writes remain in memory until saved. Save states include mounted disk contents and controller registers. ROMs and disk images must be supplied locally.

Hardware references include the [service manual](https://www.rigpix.com/vcomp/spectravideo_svi318-328_service.pdf), [port map](https://www.samdal.com/svports.htm), [memory banking](https://www.samdal.com/svmemorybanks.htm), [SV-805 manual](https://hansotten.file-hunter.com/uploads/files/SVI-805_Rs232UsersManual.pdf) and [disk geometry](https://www.kernelcrash.com/blog/emulating-floppy-drives-on-the-spectravideo-sv-318/2020/08/09/).

Cassette recording captures PC5 while PC4 is low and exports mono PCM WAV. The recording position is included in save states. A CLOAD test of the exported WAV remains to be verified. Disk density and interrupt signalling are modelled at the register level. Full boot verification requires a compatible local disk image.
