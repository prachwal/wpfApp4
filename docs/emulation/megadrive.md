# Sega Mega Drive / Genesis

## Profiles and media

The module exposes NTSC and PAL profiles (`megadrive-ntsc`, `megadrive-pal`). It loads local raw `.bin`, `.md`, or `.gen` images from the cartridge dialog or `emulator_media`. Images must be even-length and 8 bytes to 8 MiB. No BIOS is bundled. Cartridge images are read-only. Above 4 MiB the SSF2 bank registers (`$A130F3`-`$A130FF`, odd bytes) choose which 512 KiB page of the image appears in each window from `$080000` to `$380000`; window 0 is fixed to page 0, power-on pages are 0-7 and a page past the end of the image reads `$FF` (sources: Sega Retro and Plutiedev, SSF2 mapper; no mapper game ROM was available, so it is tested with synthetic images only). Up to 4 MiB the registers are ignored. SRAM recognized from a cartridge header is stored beside the ROM as `<rom name>.srm`: loaded when the cartridge is inserted (only if the file has exactly the declared size), written after two seconds without further writes, on eject, on power cycle and on dispose. The `.srm` is a writable medium (`MediaLocks` slot `sram`, one machine at a time) and is never overwritten when it changed outside or has the wrong size: the write goes to `<rom name>.conflict-<time>.srm`. Only headers with an even SRAM start address are recognized; the common odd-byte-only form (`$200001`) is not, so those games get no SRAM yet.

The machine combines the shared MC68000 and Z80 cores with a Mega Drive bus, Mode 5 VDP, SN76489-style PSG, and a local YM2612 approximation. The module provides the shared raster debugger, save states, controller input, WinMM playback, WAV capture, and cartridge media actions.

## Implemented behavior

- 24-bit main bus with cartridge and work RAM mirrors, I/O ports, controller data/control, VDP ports, Z80 window, BUSREQ/RESET controls, and header-based SRAM.
- Z80 private 8 KiB RAM, 9-bit serial bank shift into a 32 KiB cartridge window, and distinct bus-grant/reset states.
- VDP control/data command halves, register writes, buffered reads, a four-word FIFO, VRAM/CRAM/VSRAM, H32/H40 tile layers, window, linked sprites, H/V interrupt status and acknowledge, memory-to-VDP/fill/copy DMA, and NTSC/PAL visible-line mapping.
- PSG tone/noise generation and simplified YM2612 bank/register/timer/DAC audio. Snapshot state includes CPU state, device registers/phases, FIFO/DMA progress, audio buffers, and controller/bus state.

## Fidelity limits

CPU timing is instruction-level. Device clocks use integer accumulators, but 68000/Z80 instructions do not interleave at bus-cycle resolution. VDP writes are rendered at line boundaries; mid-line changes do not split scanlines. FIFO slot budgets and memory-to-VDP DMA stalls are approximate (one main-CPU cycle per transferred word); fill and VRAM-copy do not stall the 68000.

The YM2612 produces a simplified sine/operator mix with approximate envelopes, algorithms, busy status, timers, and DAC. It is not a faithful OPN2 implementation: operator routing, rate tables, detune, LFO, and chip timing need further work. The debugger covers the 24-bit 68000 address space. The Z80 has no debugger. TMSS, Mega-CD, 32X, Master System mode, and special cartridge mappers are not implemented. The Z80 receives a VBlank interrupt pulse of about 2,573 master ticks (VDP clock ÷2); the countdown is approximate and CPU instruction timing remains coarse.

## Verification

Synthetic-ROM tests cover reset vectors, ROM/RAM mapping, SSF2 banking, SRAM and its `.srm` file, controller bus gates, Z80 bank shifting, VDP FIFO/DMA/priority/interrupts, PSG output, YM timers/DAC, VBlank-to-Z80 pulse, and machine save-state restoration. The Release best-of-five benchmark warms three frames, measures 25,000 68000 cycles, and currently reports 2.994 ms with 0 B allocated. Runtime MCP smoke remains a separate integration check.

## References

- [Sega Genesis Technical Overview](https://www.backoldgaming.com/data/medias/files/documents/Genesis_Technical_Overview.pdf)
- [Sega Genesis Software Manual](https://nemesis.hacking-cult.org/MegaDrive/Documentation/GenesisSoftwareManual.pdf)
- [Mega Drive VDP notes](https://md.railgun.works/index.php?title=VDP)
- [YM2612 reference](https://www.smspower.org/maxim/Documents/YM2612)
- [Genesis Technical Overview](https://segaretro.org/images/1/18/GenesisTechnicalOverview.pdf) (VDP/V-INT and Z80 interrupt wiring)
- [higan Mega Drive VDP implementation](https://github.com/higan-emu/higan) (reference for the short Z80 VBlank interrupt pulse)
- [Mega Drive implementation plan](plans/m68000/05-sega-megadrive.md)
