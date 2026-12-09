# Apple Lisa emulation

The `applelisa` module provides a Lisa 2/5 baseline and a limited Lisa 2/10 profile. It uses the shared MC68000 core, a Lisa-specific segment MMU and bus, two shared VIA 6522 devices, and a monochrome framebuffer.

## Profiles and firmware

- `lisa2-5`: 512 KiB RAM.
- `lisa2-10`: 1 MiB RAM. Its Widget disk is not emulated.
- An optional 16 KiB high boot ROM can be placed at `roms/applelisa/boot_h.rom`. No ROM is distributed. Without it, the UI reports missing firmware and frame stepping is disabled.

## Implemented hardware

The MMU has four contexts with 128 SOR/SLR descriptors each. Logical addresses use a 17-bit segment offset, and bus translation checks segment permissions and bounds using the CPU function code. Translation faults are passed to the CPU as bus errors with their logical address and access direction. The special address space exposes ROM and MMU descriptor registers. Physical I/O is decoded after translation.

The machine includes installed RAM, VIA-mapped peripheral registers, a simple vblank interrupt, and a 720×364 one-bit framebuffer selected through the video page latch. Set bits render black. The 1983 Hardware Manual assigns `$E018` and `$E01A` as reset/set controls for the vertical-retrace interrupt mask; writes to these registers do not acknowledge a pending interrupt. This mask behavior has ROM-free bus tests. VIA clocks use separate integer dividers. The Z8530 SCC maps channel B control/data at `$00D241`/`$00D245` and channel A at `$00D243`/`$00D247`; its interrupt is level 6 autovector. Save states include CPU, MMU, RAM, VIA, SCC, video and clock-divider state.

## Current limitations

This is not a bootable Lisa system yet. SCC is connected to its bus and interrupt line, but neither channel is connected to the shared host serial panel. The shared SCC currently models only basic asynchronous behavior and does not time transmitted characters. Keyboard/COPS protocol, floppy command/status protocol, ProFile drive handshake/media, audio output, and Lisa 2/10 Widget are absent. The FDC shared-memory window is only a byte-lane mapping; it does not imply a functioning drive. Raster phase, the 90-microsecond vertical-retrace status, and the remaining `$F800` status bits are not modeled; video/vblank timing is approximate. The debugger covers the 24-bit logical address space through the Lisa MMU.

## COPS input protocol: source findings

The keyboard/mouse COPS is reached through the keyboard VIA at odd physical addresses `$00DD81–$00DD9F`, with VIA registers spaced by two bytes. Keyboard events are one byte: bit 7 is key-down, bits 6–4 select the key row, and bits 3–0 select the key within that row. The reset handshake is byte `$80`, followed by the keyboard identifier. Special keyboard-side event values include `$FF` (keyboard COPS failure), `$FD` (keyboard reconnect/identifier), `$FC` (timer), and `$FB` (software power-off). The key matrix is documented in the September 1982 manual; the April 1983 reprint's matrix figure is not legible enough to use as the key-map source.

Mouse command `$70 | (enable << 3) | cadence` enables/disables reports and sets the cadence in 4 ms units. A poll returns three bytes: `$00`, signed X delta, signed Y delta; each delta is limited to ±127. The mouse button is reported as keyboard key `$06` with bit 7 indicating press. Clock responses use the sequence `$80, $Ey, dd, dh, hm, ms, st` for date, hour, minute, second, and tenths. The interface uses the VIA ORA command/data path; the I/O COP's `SO` connects to CA1, while keyboard serial clock synchronization uses the VIA shift path. The exact pin-level sequencing and the ROM's command cadence still need executable VIA tests before implementing the HLE.

## Hardware references

- [Apple Lisa Hardware Manual (September 1982)](https://bitsavers.trailing-edge.com/pdf/apple/lisa/hardware/Lisa_Hardware_Manual_Sep82.pdf)
- [Apple Lisa Hardware Manual (April 1983), interrupt mask and processor-board status](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/applelisa/AppleLisa%20-%20HardwareManual1983.pdf#page=66)
- [Apple Lisa Hardware Manual (April 1983), keyboard, reset, mouse and clock](https://lisa.sunder.net/LisaHardwareManual1983.pdf#page=56)
- [Apple Lisa Hardware Manual (September 1982), keyboard matrix](https://bitsavers.trailing-edge.com/pdf/apple/lisa/hardware/Lisa_Hardware_Manual_Sep82.pdf#page=56)
- [MAME Lisa MMU implementation](https://raw.githubusercontent.com/mamedev/mame/master/src/mame/apple/lisammu.cpp)
- [MAME Lisa machine implementation](https://raw.githubusercontent.com/mamedev/mame/master/src/mame/apple/lisa.cpp)
