# Memotech MTX 500 / 512

Memotech MTX 500 and MTX 512 are 8-bit home computers released by Memotech in 1983, based on the Zilog Z80 processor running at 4.0 MHz, featuring the Texas Instruments TMS9918A VDP and SN76489 PSG sound generator.

## Specifications
- **CPU**: Zilog Z80 @ 4.0 MHz
- **Video**: TMS9918A VDP (256×192, 16 colors, hardware sprites)
- **Audio**: SN76489 Programmable Sound Generator (3 square wave channels + 1 noise channel)
- **Memory**: 32 KB RAM (MTX 500) or 64 KB RAM (MTX 512), 24 KB ROM (8 KB OS ROM + 8 KB Paged ROM + 8 KB Assembler/BASIC ROM)
- **I/O**: Keyboard matrix, Z80 CTC, Centronics printer, optional DART and SDX interfaces.

## Implementation in WpfApp4
- Emulation library: `WpfApp4.Emu.Machines.Mtx`
- WPF module: `WpfApp4.Modules.Mtx` (Module ID `"mtx"`, Order 81)
- Profiles: `mtx500` (32 KB RAM) and `mtx512` (64 KB RAM)

## Peripherals

- `.mtx` byte images and `.cas` pulse intervals feed CTC channel 3. Playback starts when the emulated motor is enabled, with a fresh pilot tone on each motor start. The `.mtx` name header includes the two bytes discarded by the ROM loader. Playback, stop and rewind are available in the sidebar. Port `0x03` exposes cassette output; recording to a host file is not implemented.
- DART channel A is connected to the serial panel at ports `0x0C–0x0F`. The shared SIO models transfers at character level.
- SDX uses WD1793 registers at `0x10–0x13` and drive control at `0x14`. Supply `roms/mtx/sdx.rom` under the application directory to enable the interface and ROM page 5. Two drives accept read-only raw 160, 320 or 640 KiB images. The 320 KiB geometry is interpreted as 40 tracks and two sides. FDX/HDX and disk writes are not implemented.
- Centronics data and strobe use ports `0x04` and `0x00/0x04` respectively. The printer and serial panels are accessible through the runtime MCP contracts.

Port and timing references are [MEMU](https://github.com/Memotech-Bill/MEMU/tree/main/src/memu) and the [MTX service manual](https://www.rigpix.com/vcomp/memotech_mtx500-512_service.pdf).
