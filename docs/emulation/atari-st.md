# Atari ST emulator

The Atari ST module models a 68000 with 512 KiB or 1 MiB RAM, 192 KiB local TOS/EmuTOS ROM, the Shifter's three planar modes, a basic MC68901, YM2149, keyboard/mouse IKBD, two ACIAs, and DMA with WD17xx-compatible sector I/O.

## Profiles and ROM

Profiles are `st-520-pal`, `st-1040-pal`, and `st-1040-mono`. Color uses a 512-cycle × 313-line frame; monochrome uses 224 × 501 and 640×400 pixels. ROM files are not included. The module checks `roms/atarist/etos192k.img`, `etos192.img`, and `tos104.img`, accepting only 192 KiB images. EmuTOS is an open-source boot option; original Atari ROMs must be supplied by the user.

Without a matching ROM the machine still runs for device tests, but it does not boot TOS. A visible UI note reports the missing image.

## Implemented behavior

- The first 2 KiB and I/O space are Supervisor-only. User accesses raise the 68000 bus-error exception with the failing address, direction, and function code. The first eight bytes initially shadow the beginning of ROM for reset vectors; a low-vector write removes that overlay. Unpopulated RAM outside the selected profile reads as open bus.
- The Shifter renders Low (320×200×16), Medium (640×200×4), and High (640×400 monochrome) planar data into a 640×400 framebuffer. As on the real colour monitor the picture is 4:3 in every mode, so medium-resolution pixels are 2.4 times taller than wide. Screen base is aligned to 256 bytes. HBL/VBL pending state feeds IPL 2/4.
- The MFP provides GPIP edge detection, enable/pending/mask/in-service registers, software/automatic EOI, the 16-level priority ordering, and timers A–D. Timer C is testable at 200 Hz. The 2.4576 MHz MFP clock conversion preserves its fractional remainder.
- YM2149 is selected/read at `$FF8800` and written at `$FF8802`. Port A selects the floppy side (bit 0 inverted: 1 = side 0) and the active-low drive A/B lines. PCM samples are delivered to WinMM and can be saved as WAV, following the user's audio settings.
- IKBD reset requires the complete `80 01` command and replies with `F0`. Keyboard make/break, basic mouse packets, and joystick interrogation are implemented. The separate MIDI ACIA has local register state but no host MIDI connection.
- The host mouse over the screen drives the IKBD mouse while the machine runs: relative motion only, both buttons, scaled to the Shifter resolution. The ST mouse has no absolute position, so when the host pointer enters the picture the guest pointer is first run into the bottom-right corner and then moved under it. It can drift again after a resolution change or when a program applies its own mouse scaling; leaving and entering the picture realigns it.
- There is no blitter: `$FF8A00–$FF8A3F` raises a bus error, which is how TOS detects its absence.
- `.st` and `.msa` disks are validated and held in memory. DMA reads/writes sectors through `$FF8604–$FF860D`; eject writes dirty sectors through `MediaFileVersion` and writable media is claimed via `MediaLocks`. Save states include a byte copy of the inserted disk and controller transfer state, without serializing host file/interface objects.
- The generic `IEmulatorRuntimeController` disk insert/eject methods expose the first drive to the standard MCP media route. Drive index 0 is supported.

## Limits

This is instruction-level hardware modeling; CPU bus arbitration, wait states, raster effects, and MFP timer phases are not cycle-exact. The shifter does not model overscan or mid-line frequency changes. The IKBD key map covers ASCII letters, digits, space, Enter, Backspace, and Tab, not the complete Atari keyboard matrix or every IKBD command. MIDI is not routed to the host. ACSI/SCSI and Blitter/STE hardware are absent. The shared debugger contract addresses only the low 64 KiB. Boot compatibility depends on a local ROM; EmuTOS 192 KiB boots to the GEM desktop with menu and mouse pointer, original TOS has not been checked.

## Local test images

Place legally obtained files under ignored `roms/atarist/`:

- `etos192k.img` or `etos192.img`, exactly 192 KiB, for open-source ROM boot checks.
- `tos104.img`, exactly 192 KiB, for original TOS checks.
- `.st` or `.msa` floppy images for media testing.

The machine does not download ROMs or disk images.

## References

- [Atari ST hardware specification](https://www.cpcwiki.eu/imgs/b/b1/Atari_ST_-_Hardware_Specification.pdf)
- [Atari 520ST/1040ST service manual](https://static1.squarespace.com/static/594040cc893fc090cfc35581/t/5d5faeb3bd6c5400011d5c94/1566551771173/Atari%2B520ST%2B1040ST%2BService%2BManual%2BMauritron.pdf)
- [Atari ST all-together hardware manual](https://devlynx.ti-fr.com/ST/dev-docs.atariforge.org/alltogether.pdf)
- [MC68901 MFP overview](https://temlib.org/AtariForumWiki2018/index.php/MFP_MK68901)
- [Floppy and DMA programming](https://info-coach.fr/atari/documents/_mydoc/FD-HD_Programming.pdf)
- [MSA floppy image format](https://info-coach.fr/atari/documents/_mydoc/FD_Image_File_Format.pdf)
- [EmuTOS releases](https://github.com/emutos/emutos/releases)

Related implementation plan: [04-atari-st.md](plans/m68000/04-atari-st.md). Machine inventory: [machines-roadmap.md](machines-roadmap.md). Capability tracking: [machine-capabilities-checklist.json](machine-capabilities-checklist.json).
