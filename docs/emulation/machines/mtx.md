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

- `.mtx`, `.cas` and `.wav` feed CTC channel 3. The sidebar can record the `0x03` MIC signal during motor operation and export it as PCM WAV. Playback, stop and rewind are available in the sidebar.
- `emulator_control` supports paced `send_text` for letters, digits, spaces, quotes and Enter. An unsupported character rejects the whole input. SAVE/LOAD was verified with the local BASIC ROM and a recorded WAV.
- DART channels A and B have independent registers at `0x0C–0x0F`. The serial panel connects to A; B is available through the bus API. The shared SIO models transfers at character level.
- SDX uses WD1793 registers at `0x10–0x13` and drive control at `0x14`. Supply `roms/mtx/sdx.rom` under the application directory to enable the interface and ROM page 5. Two drives accept raw 160, 320 or 640 KiB images. Changes are buffered and saved explicitly or on eject. An externally changed image is saved beside the original.
- The communications board provides two serial channels and is connected by default. Disconnecting it disables both channels. FDX requires this board, MTX512 and `roms/mtx/fdx.rom` (8 KiB). The original E435 boots CP/M from Type 03 automatically and Type 07 through `BB07` in the ROM monitor. `DIR` and `STAT` return to the command prompt. The 5.25-inch READY reset uses the next nominal index edge. An optional SASI transport supports local 256-byte-block images through MCP `harddisk_insert` and `harddisk_eject`. Original HDX CP/M compatibility remains unverified. See [FDX/HDX diagnostics](../plans/peripheral-gaps/mtx-fdx-hdx.md).
- Centronics data and strobe use ports `0x04` and `0x00/0x04` respectively. The printer and serial panels are accessible through the runtime MCP contracts.

Port and timing references are [MEMU](https://github.com/Memotech-Bill/MEMU/tree/main/src/memu) and the [MTX service manual](https://www.rigpix.com/vcomp/memotech_mtx500-512_service.pdf).
