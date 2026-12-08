# Commodore Amiga 500 emulation

The `amiga` module is an intentionally partial PAL OCS baseline. It provides the MC68000 memory map and overlay, two CIA8520 register/timer devices, custom-chip interrupt/DMA control registers, the Copper, and a LoRes/HiRes bitplane renderer. It is not a bootable Amiga yet; DiagROM 2.0 reaches its main menu and takes keyboard and mouse input.

## Profiles and local firmware

- `a500-pal-512k`: 512 KiB Chip RAM.
- `a500-pal-1m`: 512 KiB Chip RAM plus 512 KiB Slow RAM at `$C00000`.
- A local 256 KiB `kick13.rom` or 512 KiB `kick204.rom` may be placed under `roms/amiga/`. No ROM image is included. Only the file name and size are checked, so a diagnostic ROM such as [DiagROM](https://www.diagrom.com) runs under the same name; its main menu appears after about 80 seconds of emulated time. When no supported ROM is found, the UI disables guest CPU stepping.

The 256 KiB image is mirrored through `$F80000-$FFFFFF` and appears at `$FC0000-$FFFFFF`; a 512 KiB image fills `$F80000-$FFFFFF`. Reset overlay maps the ROM low until CIA-A's effective PA0 output is driven low through PRA/DDRA.

## Implemented hardware

How much of each chip works and what is missing: [amiga-chip-status.md](amiga-chip-status.md) (in Polish).

The bus decodes addresses as Gary does: Chip RAM repeats through `$000000-$1FFFFF`; the CIAs answer across `$A00000-$BFFFFF`, CIA-A on the odd bytes while A12 is low and CIA-B on the even ones while A13 is low; the custom chips show through `$C00000-$DFFFFF` wherever Slow RAM or the clock space does not answer, and repeat every 512 bytes; the autoconfig space is empty and reads `$FF`. The RESET instruction resets both CIAs (so the overlay returns) and the custom chips, not the memory. Both CIAs are the shared 6526 core in its 8520 variant: ports, E-clock timers A/B with PB6/PB7 output, a binary 24-bit TOD/alarm (CIA-A counts frames, CIA-B counts lines), the serial shift register, the FLAG input (nothing drives it until there is a floppy drive), ICR mask set/clear and read-to-clear flags. Turning the 8520 serial port between input and output restarts its bit count. Save states keep a half-shifted byte. The custom register block implements DMACON, INTENA, INTREQ and ADKCON SET/CLR writes and the Paula interrupt priority levels. VPOSR and VHPOSR read the beam position (line and colour clock, at instruction granularity), and a byte written to a custom register lands in both halves of the word, as on a real 68000 bus. DiagROM uses both to flash the background colour while it waits for a key, so coloured bands there are expected.

The Copper executes MOVE, WAIT and SKIP while DMACON has DMAEN and COPEN, restarts from COP1LC at every vertical blank, obeys COPJMP1/2 and the COPCON protection of registers below `$80`, and can raise its interrupt. It runs before and after each line is drawn, so a change affects whole lines; DMA slots are not arbitrated. A WAIT or SKIP with BFD (bit 15 of the second word) clear also needs the blitter to be idle.

The blitter (`AmigaBlitter`) runs area mode, which copies with the A and B shifters (ASH and BSH, with AFWM and ALWM masks), minterms from LF, inclusive and exclusive fill with FCI, BZERO, descending mode and per-channel modulos, and line mode, which covers all eight octants and SING. A BLTSIZE write sets BBUSY (DMACONR bit 14) at once. The blit itself is computed once DMAEN and BLTEN are both set; until then it stays pending. The estimated CPU time (4 cycles per word, plus 2 for B and 2 more when C and D are both on, or 8 per line pixel) counts down only while DMAEN and BLTEN are set; then BBUSY clears and the BLIT interrupt is raised. There is no DMA slot arbitration: the countdown pauses when DMA is switched off, and the computed result does not change.

Denise renders OCS indexed bitplanes, LoRes (1–5 planes) and HiRes (1–4 planes), with RGB12 palette entries to a 640×256 frame that starts at beam line `$2C`; LoRes pixels are doubled. Bitplanes are drawn only while DMACON has DMAEN and BPLEN. DIWSTRT/DIWSTOP and DDFSTRT/DDFSTOP are ignored, so only the standard PAL window is shown. The vertical blank interrupt is raised at line 0. Bitplane fetch and raster timing are line-granular. Snapshots include CPU, RAM, CIA, custom-register, Copper, Denise and clock state.

## Keyboard and mouse

The A500 keyboard sends raw key codes through CIA-A's serial port (rotated and inverted, with the serial interrupt) and waits for the handshake pulse. Without one within 143 ms it clocks single sync bits until it gets one, then sends `$F9` and the lost code again. After a reset it first synchronizes that way and sends the power-up key stream (`$FD`, held keys, `$FE`). A full buffer is reported with `$FA`. Ctrl with both Amiga keys resets the machine (`emulator_control` `reset` does the same over MCP). The buffer holds 256 codes, not the real controller's 10, so that pasted text fits. Host keys are mapped by position (US layout) while the screen has the focus; PageUp/PageDown (or the Windows keys) are the Amiga keys and Insert is Help. F1–F10 go to the Amiga while the screen is focused, so F5/F9 quick save and load work only with the focus elsewhere. `send_text` types the same keys.

The port 1 mouse drives the `JOY0DAT` counters; the left button is CIA-A PA6 and the right one `POTGOR` bit 10, both active low. The host mouse over the screen moves it relatively, one count per LoRes pixel. `set_mouse` moves it and holds the left button; it has no right button.

## Limitations

Sprites, HAM, EHB, Dual Playfield, interlace and ECS are not implemented. The blitter has no DMA slot arbitration. The serial port (UART) is not implemented. Paula disk/audio DMA is absent; no ADF disk insertion or MFM stream is supported. ADF is a sector image (80×2×11×512), not raw tracks. Joystick and host audio/WAV are absent. CIA register timing is not cycle-exact, and `Cpu68000` is instruction-level, so there is no cycle-exact DMA slot arbitration. The debugger contract exposes only the low 16-bit address window.

## Hardware references

- [Amiga Hardware Reference Manual, 3rd edition](https://www.ikod.se/wp-content/uploads/2020/08/Amiga_Hardware_Reference_Manual_3rd_Edition.pdf)
- [Amiga Hardware Manual: Blitter line mode](https://amigadev.elowar.com/read/ADCD_2.1/Hardware_Manual_guide/node0128.html)
- [Amiga Hardware Manual: CIA register details](https://amigadev.elowar.com/read/ADCD_2.1/Hardware_Manual_guide/node012E.html)
- [Amiga System Programmer's Guide](https://www.ikod.se/wp-content/uploads/2018/10/Amiga_System_Programmers_Guide_1988_Abacus.pdf)
