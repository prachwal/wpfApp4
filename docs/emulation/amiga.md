# Commodore Amiga 500 emulation

The `amiga` module is an intentionally partial PAL OCS baseline. It provides the MC68000 memory map and overlay, two CIA8520 register/timer devices, custom-chip interrupt/DMA control registers, and a basic LoRes bitplane renderer. The model is useful for focused hardware tests; it is not a bootable Amiga yet.

## Profiles and local firmware

- `a500-pal-512k`: 512 KiB Chip RAM.
- `a500-pal-1m`: 512 KiB Chip RAM plus 512 KiB Slow RAM at `$C00000`.
- A local 256 KiB `kick13.rom` or 512 KiB `kick204.rom` may be placed under `roms/amiga/`. No Kickstart image is included. When no supported ROM is found, the UI disables guest CPU stepping.

The 256 KiB image is mirrored through `$F80000-$FFFFFF` and appears at `$FC0000-$FFFFFF`; a 512 KiB image fills `$F80000-$FFFFFF`. Reset overlay maps the ROM low until CIA-A's effective PA0 output is driven low through PRA/DDRA.

## Implemented hardware

The bus decodes Chip RAM, optional Slow RAM, CIA byte lanes, custom registers and Kickstart aliases. CIA-A is on the lower byte lane and CIA-B on the upper lane. CIA8520 includes port/DDR state, E-clock timers A/B, a binary 24-bit TOD/alarm, ICR mask set/clear and read-to-clear flags. The custom register block implements DMACON, INTENA, INTREQ and ADKCON SET/CLR writes and the Paula interrupt priority levels.

Denise currently renders OCS LoRes indexed bitplanes (1–5 planes) and RGB12 palette entries to a 320×256 frame. Six-plane HAM/EHB, bitplane fetch and raster timing are line-granular. Snapshots include CPU, RAM, CIA, custom-register, Denise and clock state.

## Limitations

Copper, Blitter, sprites, HiRes, HAM, EHB, Dual Playfield and ECS are not implemented. Paula disk/audio DMA is absent; no ADF disk insertion or MFM stream is supported. ADF is a sector image (80×2×11×512), not raw tracks. Keyboard shift protocol, mouse, joystick, and host audio/WAV are absent. CIA timer external inputs and TOD source are approximate, and `Cpu68000` is instruction-level, so there is no cycle-exact DMA slot arbitration. The debugger contract exposes only the low 16-bit address window.

## Hardware references

- [Amiga Hardware Reference Manual, 3rd edition](https://www.ikod.se/wp-content/uploads/2020/08/Amiga_Hardware_Reference_Manual_3rd_Edition.pdf)
- [Amiga Hardware Manual: Blitter line mode](https://amigadev.elowar.com/read/ADCD_2.1/Hardware_Manual_guide/node0128.html)
- [Amiga Hardware Manual: CIA register details](https://amigadev.elowar.com/read/ADCD_2.1/Hardware_Manual_guide/node012E.html)
- [Amiga System Programmer's Guide](https://www.ikod.se/wp-content/uploads/2018/10/Amiga_System_Programmers_Guide_1988_Abacus.pdf)
