# Apple Lisa emulation

The `applelisa` module provides a Lisa 2/5 baseline and a limited Lisa 2/10 profile. It uses the shared MC68000 core, a Lisa-specific segment MMU and bus, two shared VIA 6522 devices, and a monochrome framebuffer.

## Profiles and firmware

- `lisa2-5`: 512 KiB RAM.
- `lisa2-10`: 1 MiB RAM. Its Widget disk is not emulated.
- An optional 16 KiB high boot ROM can be placed at `roms/applelisa/boot_h.rom`. No ROM is distributed. Without it, the UI reports missing firmware and frame stepping is disabled.

## Implemented hardware

The MMU has four contexts with 128 SOR/SLR descriptors each. Logical addresses use a 17-bit segment offset, and bus translation checks segment permissions and bounds using the CPU function code. Translation faults are passed to the CPU as bus errors with their logical address and access direction. The special address space exposes ROM and MMU descriptor registers. Physical I/O is decoded after translation.

The machine includes installed RAM, VIA-mapped peripheral registers, a 60 Hz frame clock (84,896 CPU cycles per frame), and a 720×364 one-bit framebuffer selected through the video page latch. Set bits render black. The 1983 Hardware Manual assigns `$E018` and `$E01A` as reset/set controls for the vertical-retrace interrupt mask; writes to these registers do not acknowledge a pending interrupt. When enabled, `$F800` status bit 2 is set for 458 CPU cycles (about 89.9 μs); acknowledging the level-1 interrupt does not shorten that status pulse. Internal Lisa interrupts use 68000 autovectors: other internal sources at level 1 use vector-table address `$64`, while keyboard/COPS at level 2 uses `$68`; IACK clears the pending level-1 VBL latch. ROM-free tests cover both CPU vector paths, the mask, pulse duration, and save-state restoration. VIA clocks use separate integer dividers. The Z8530 SCC maps channel B control/data at `$00D241`/`$00D245` and channel A at `$00D243`/`$00D247`; its interrupt is level 6 autovector. Save states include CPU, MMU, RAM, VIA, SCC, video and clock-divider state.

## Current limitations

This is not a bootable Lisa system yet. Serial port A (SCC channel A) is connected to the shared host serial panel and the `emulator_control` `serial_*` actions; the cable carries bytes only (no modem lines, no transmit timing, shared adapter `SccSerialPort` with the Macintosh), and it is served while the machine steps, so without the boot ROM nothing moves. Serial port B is not connected. The shared SCC currently models only basic asynchronous behavior. Keyboard/COPS protocol, floppy command/status protocol, ProFile drive handshake/media, audio output, and Lisa 2/10 Widget are absent. The FDC shared-memory window is only a byte-lane mapping; it does not imply a functioning drive. Raster line phase and sync signals, the remaining `$F800` status bits, and exact retrace onset are not modeled; the retrace status pulse is quantized to whole CPU cycles. The debugger covers the 24-bit logical address space through the Lisa MMU.

## COPS input protocol: source findings

The keyboard/mouse COPS is reached through the keyboard VIA at odd physical addresses `$00DD81–$00DD9F`, with VIA registers spaced by two bytes. Keyboard events are one byte: bit 7 is key-down, bits 6–4 select the key row, and bits 3–0 select the key within that row. The reset handshake is byte `$80`, followed by the keyboard identifier. Special keyboard-side event values include `$FF` (keyboard COPS failure), `$FD` (keyboard reconnect/identifier), `$FC` (timer), and `$FB` (software power-off). The key matrix is documented in the September 1982 manual; the April 1983 reprint's matrix figure is not legible enough to use as the key-map source.

Mouse command `$70 | (enable << 3) | cadence` enables/disables reports and sets the cadence in 4 ms units. A poll returns three bytes: `$00`, signed X delta, signed Y delta; each delta is limited to ±127. The mouse button is reported as keyboard key `$07` with bit 7 indicating press; `$87` reports a connected mouse and `$07` a disconnected one. Clock responses use the sequence `$80, $Ey, dd, dh, hm, ms, st` for date, hour, minute, second, and tenths.

The host-to-COPS command path and keyboard event path are distinct. The manual describes commands written to/read from VIA port A, including I/O-port enable/disable, clock access, keyboard indicators, and NMI-character selection. The Lisa boot-ROM listing shows the host setup: ACR bit 0 enables the port-A input latch; PCR is ORed with `$09`; the ROM clears VIA interrupt flags and sends the port-on, mouse-disable, and NMI-key commands. Its command routine writes through the no-handshake port-A alias, polls PB6 (`CRDY`) through low then high ready phases, drives DDRA to `$FF` for the data transfer, waits about 40 ms, restores DDRA to input, then enables CA1. Each ready poll is about 6.4 μs plus up to 2 μs VIA synchronization, with roughly 10 ms timeouts. The ROM reset routine drives ORB0 low with DDRB0 as output and holds reset for 12 ms. Its read routine polls IFR bit 1 (CA1) and reads ORA when data is ready; another queue routine times out after about 5 ms.

Keyboard events arrive only after the Lisa controller pulls the keyboard data line low for about 20 μs; the keyboard COPS may then send an ACK followed by the key byte as two nibbles. No ACK means no pending key event. The keyboard-side manual describes the serial wire and synchronization pulse through the keyboard connector, while the Lisa I/O schematic identifies the COPS and its surrounding gates. The manual and ROM establish the software-visible VIA contract, but not every electrical transition between the keyboard connector, both COPS devices, and VIA edges. Keep that lower-level pin trace open until checked against the schematic and executable VIA tests.

## Hardware references

- [Apple Lisa Hardware Manual (September 1982)](https://bitsavers.trailing-edge.com/pdf/apple/lisa/hardware/Lisa_Hardware_Manual_Sep82.pdf)
- [Apple Lisa Hardware Manual (April 1983), interrupt mask and processor-board status](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/applelisa/AppleLisa%20-%20HardwareManual1983.pdf#page=66)
- [Apple Lisa Hardware Manual (April 1983), interrupt levels and vector-table assignments](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/applelisa/AppleLisa%20-%20HardwareManual1983.pdf#page=63)
- [Apple Lisa Hardware Manual (April 1983), keyboard, reset, mouse and clock](https://lisa.sunder.net/LisaHardwareManual1983.pdf#page=56)
- [Apple Lisa Hardware Manual (September 1982), keyboard matrix](https://bitsavers.trailing-edge.com/pdf/apple/lisa/hardware/Lisa_Hardware_Manual_Sep82.pdf#page=56)
- [Apple Lisa Hardware Manual (September 1982), COPS commands and keyboard sync/ACK/data sequence](https://bitsavers.trailing-edge.com/pdf/apple/lisa/hardware/Lisa_Hardware_Manual_Sep82.pdf#page=50)
- [Apple Lisa Boot ROM 2.48 listing, COPS initialization, command and read routines](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/applelisa/AppleLisa-BootROMListing.pdf#page=67)
- [Lisa 1 System I/O schematic, keyboard/COPS interface](https://www.1000bit.it/support/schema/apple/lisa/Lisa_1_Sys_IO.pdf#page=2)
- [Apple Lisa Device Drivers Manual, VIA signal assignments](https://mirrors.apple2.org.za/ftp.apple.asimov.net/documentation/applelisa/AppleLisa-DeviceDriverManual.pdf#page=54)
- [MAME Lisa MMU implementation](https://raw.githubusercontent.com/mamedev/mame/master/src/mame/apple/lisammu.cpp)
- [MAME Lisa machine implementation](https://raw.githubusercontent.com/mamedev/mame/master/src/mame/apple/lisa.cpp)
