# Apple Lisa emulation

The `applelisa` module provides a Lisa 2/5 baseline and a limited Lisa 2/10 profile. It uses the shared MC68000 core, a Lisa-specific segment MMU and bus, two shared VIA 6522 devices, and a monochrome framebuffer.

## Profiles and firmware

- `lisa2-5`: 512 KiB RAM.
- `lisa2-10`: 1 MiB RAM. Its Widget disk is not emulated.
- An optional 16 KiB high boot ROM can be placed at `roms/applelisa/boot_h.rom`. No ROM is distributed. Without it, the UI reports missing firmware and frame stepping is disabled.
- The boot ROM is dumped as two 8 KiB halves: `341-0175-H` carries the high byte of every 68000 word and `341-0176-H` the low byte. The 16 KiB image is their byte interleave, `boot_h.rom[2i] = high[i]`, `boot_h.rom[2i+1] = low[i]`; a plain concatenation of the halves gives a reset vector that leaves the ROM. The image used in local testing starts with SSP `$00000480` and PC `$00FE00F6`.

## Implemented hardware

The MMU has four contexts with 128 SOR/SLR descriptors each. Logical addresses use a 17-bit segment offset, and bus translation checks segment permissions and bounds using the CPU function code. Translation faults are passed to the CPU as bus errors with their logical address and access direction. An SLR descriptor carries the access mode in bits 11–8 and the length limit in bits 7–0: 4 read-only stack, 5 read-only, 6 read/write stack, 7 read/write, 9 I/O, 15 special space, anything else is an invalid segment. SOR bits 11–0 are the base in 512-byte blocks. The mode also selects the space of the translated address: `Ram` reads and writes the installed RAM, `Io` goes to the physical I/O decode below, and `Special` reaches the ROM mirror and the SOR/SLR descriptor registers — the boot ROM's own descriptors ($0700 RAM, $0900 I/O, $0F00 special) only make sense in that layout, and a translation with the mode nibble in bits 15–12 would call every one of them invalid.

Three windows sit outside the translated space, all taken from the boot ROM's own code:

- **SETUP mode** (`LisaMmu.Setup`, set at reset): an address with A14 = 0 is decoded as the special space by the address alone, so the ROM can read its own image and programme descriptors before any segment exists. `$E008`/`$E00A` and `$E00C`/`$E00E` are the set/clear flip-flops of the two context bits, `$E010`/`$E012` enter and leave SETUP mode. The ROM drives all of them from *reads* as well as writes (`TST.B $FCE010` before each descriptor pair, `CLR.B $FCE012` after it), so both directions act and the values read back as zero; the hard-error pair `$E01C`/`$E01E` is decoded and ignored.
- **Bank 0 of the special space** `$0000-$3FFF`: the boot ROM mirror with RAM underneath. The Lisa has no ROM overlay latch — RAM is mapped over `$0000-$1FFFFF` by segment 0 and the ROM is visible only in the special space — so the ROM keeps its supervisor stack at `$000480` while it still executes and checksums itself through the `$FE0000` mirror. The bus therefore reads the ROM image at every mirror and lets a byte fall through to RAM once a write has taken it over, which keeps the stack, the exception frames and `RTS`/`RTE` coherent in both phases.
- **I/O window** `$FC0000-$FFFFFF` (A14 set): physical address = low 16 bits, decoded before translation. This is the same I/O space the MMU selects with mode 9, so the ROM reaches `$FCE00A`/`$FCE010`/`$FCE012`/`$FCE01C`/`$FCE01E` (the MMU control flip-flops), `$FCE800` (video page latch), `$FCF000` (parity error address), `$FCF800`/`$FCF801` (retrace status), `$FCD241` (SCC) and `$FCDD81` (keyboard VIA) without descriptors.

The physical I/O decode keeps the addresses the earlier implementation used — `$00C000-$00C7FF` floppy RAM, `$00D241` SCC, `$00D901` parallel VIA, `$00DD81` keyboard/COPS VIA, `$00E008-$00E01F` MMU and retrace control, `$00E800` video page latch, `$00F000` parity error address, `$00F800` retrace status — and they match the I/O space of the same hardware in MAME (`lisa_io_map`).

Every translated access reuses the one-frame cache in `LisaMmu`: a fetch inside the segment the CPU is already running from costs a key comparison instead of a descriptor table walk (the boot ROM polls the keyboard out of segment 127 for millions of cycles). Measured in Release, best of three interleaved rounds in the outside-the-repo harness: a `BRA` loop executing ROM through a type-15 descriptor costs 1.35× the old unconditional A14 = 0 shortcut that never consulted the MMU (215 ms → 293 ms per 30M cycles, and that shortcut is what rejected the ROM's stack writes and device accesses), while a RAM loop is 8% faster (346 ms → 317 ms) and 20M RAM bus accesses are 25–40% faster (read 188 ms → 142 ms, write 185 ms → 133 ms).

The machine includes installed RAM, VIA-mapped peripheral registers, a 60 Hz frame clock (84,896 CPU cycles per frame), and a 720×364 one-bit framebuffer selected through the video page latch. Set bits render black. The 1983 Hardware Manual assigns `$E018` and `$E01A` as reset/set controls for the vertical-retrace interrupt mask; writes to these registers do not acknowledge a pending interrupt. When enabled, `$F800` status bit 2 is set for 458 CPU cycles (about 89.9 μs); acknowledging the level-1 interrupt does not shorten that status pulse. Internal Lisa interrupts use 68000 autovectors: other internal sources at level 1 use vector-table address `$64`, while keyboard/COPS at level 2 uses `$68`; IACK clears the pending level-1 VBL latch. ROM-free tests cover both CPU vector paths, the mask, pulse duration, and save-state restoration. VIA clocks use separate integer dividers. The Z8530 SCC maps channel B control/data at `$00D241`/`$00D245` and channel A at `$00D243`/`$00D247`; its interrupt is level 6 autovector. Save states include CPU, MMU, RAM, VIA, SCC, video and clock-divider state.

## Boot ROM trace: where it goes and where it stops

Measured 2026-12-13 with the local image, stepping `AppleLisaMachine.Create(profile, rom)` instruction by instruction outside the app (`LisaBootRomTests` repeats the first 200 000 instructions as a regression):

| Step | Address | What happens |
| ---: | :--- | :--- |
| 1 | `$FE00F6` | Reads `$FC8000`/`$FC8008` (SLR/SOR of segment 126) as a warm-start check. A cold machine has no descriptors, so the ROM takes the `$FE0152` path: `CLR.L D7`, then checks `$FE8000`/`$FE8008` the same way and continues at `$FE0194`. |
| 2 | `$FE0194` | Checksum over `$FE0000`..`$FE3FFE` = `$C085`, matching the image. |
| 3 | `$FE01B8`→`$FE022A` | Descriptor walk: writes rotating patterns into every SOR/SLR of context 0 through `$008000`…`$FE8000` (+`$20000` per segment, `$8008` for the SOR half) and reads them back. |
| 4 | `$FE02C6` | Programmes segments 0–15 as RAM (`SOR = segment × $100`, `SLR = $0700`), segments 126/127 as I/O (`$FC8000` = `$0900`, SOR 0) and special (`$FE8000` = `$0F00`, SOR 0), verifying each pair with a `$FCE010`/`$FCE012` SETUP pulse. |
| 5 | `$FE0352` | `TST.B $FCE00A` — the first access outside the special space (physical `$E00A`, the SEG1 context flip-flop; the earlier diagnosis read the same access as the keyboard/VIA area). With the I/O window it reads that register instead of raising a bus error; before the fix this access was the double bus fault. |
| 6 | `$FE0440` | Leaves SETUP mode (`CLR.B $FCE012`), writes `$AF`/`$2F` to `$FCE800` (video page latch) and runs the RAM sizing test: pattern write/read at `$000000`, `$020000`, … `$1E0000`, then programmes the descriptors for every segment it found. |
| 7 | `$FE2DBE` | Waits forever for a keyboard byte: `MOVE.B $1A(A0),D0` (`$FCDD9B`, IFR) / `BTST #1` (CA1) / `BEQ` back, then reads ORA. |

At that point the CPU is *not* halted or shut down, the video page latch is `$0F`, about 20 KiB of RAM is in use, and the frame is the Lisa startup screen: the bordered “RESTART / STARTUP FROM …” panel with the PROFILE icon and the mouse pointer. What is missing is the keyboard/COPS protocol: nothing ever raises CA1 on the keyboard VIA, so the ROM never reads a key and never selects a startup device.

## Current limitations

This is not a bootable Lisa system yet: the boot ROM reaches its startup panel and then waits for the keyboard. Keyboard/COPS protocol, floppy command/status protocol, ProFile drive handshake/media, audio output, and Lisa 2/10 Widget are absent, so the panel's buttons and the floppy boot path stay inert. Serial port A (SCC channel A) is connected to the shared host serial panel and the `emulator_control` `serial_*` actions; the cable carries bytes only (no modem lines, no transmit timing, shared adapter `SccSerialPort` with the Macintosh), and it is served while the machine steps, so without the boot ROM nothing moves. Serial port B is not connected. The shared SCC currently models only basic asynchronous behavior. The FDC shared-memory window is only a byte-lane mapping; it does not imply a functioning drive. Raster line phase and sync signals, the remaining `$F800` status bits, and exact retrace onset are not modeled; the retrace status pulse is quantized to whole CPU cycles. The debugger covers the 24-bit logical address space through the Lisa MMU.

Known differences from the hardware that the ROM does not currently notice:

- The descriptor-register context comes from the CPU function code (supervisor → context 0), not from the `$E008`–`$E00E` latch; the ROM clears that latch before programming its descriptors, so the two agree on the observed path.
- The special space is decoded from the address bits in SETUP mode and from the descriptor mode after it; a `SPECIAL` segment is mapped as base + 17-bit offset, which assumes SOR 0 like the ROM's own descriptors. Reading unimplemented special-space addresses raises a bus error.
- `$E010`/`$E012` are modelled as a SETUP flag rather than as a request that also resets the MMU; `$E018`/`$E01A` keep the mask polarity from the 1983 manual (MAME has the pair the other way round and both are write-only there).
- RAM and the I/O space are still one physical decode for translated accesses of mode 7 and 9; the ROM keeps RAM accesses below `$00C000` and I/O accesses above it, so the overlap is not exercised.
- Parity/hard-error detection, the soft-error lines (`$E014`/`$E016`) and the parity error address at `$F000` are not modelled; the registers read as zero.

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
