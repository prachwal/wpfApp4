# Atari ST emulator

The Atari ST module models a 68000 with 512 KiB or 1 MiB RAM, 192 KiB local TOS/EmuTOS ROM, the Shifter's three planar modes, a basic MC68901, YM2149, keyboard/mouse IKBD, two ACIAs, and DMA with WD17xx-compatible sector I/O. The MFP USART is clocked by Timer D and is connected to the shared RS-232 panel.

## Profiles and ROM

Profiles are `st-520-pal`, `st-1040-pal`, and `st-1040-mono`. Color uses a 512-cycle × 313-line frame; monochrome uses 224 × 501 and 640×400 pixels. ROM files are not included. The module checks `roms/atarist/etos192k.img`, `etos192.img`, and `tos104.img`, accepting only 192 KiB images. EmuTOS is an open-source boot option; original Atari ROMs must be supplied by the user.

Without a matching ROM the machine still runs for device tests, but it does not boot TOS. A visible UI note reports the missing image.

## Implemented behavior

- Raw `.img` and `.hd` ACSI images contain whole 512-byte sectors, up to 2^21 sectors. Target 0 supports TEST UNIT READY, REQUEST SENSE, INQUIRY, READ(6), and WRITE(6). ICD extended packets use the marker plus a 10-byte group-1 CDB (11 bytes total), including READ CAPACITY(10), READ(10), and WRITE(10). Completion status is GOOD or CHECK CONDITION; REQUEST SENSE returns error details. Drive index 1 is media slot `acsi-0`; writable images use `MediaLocks` and `MediaFileVersion`, with conflicts written to a conflict copy. Save states include a copy of the ACSI image and retain its host path and writable flag for media ownership/write-back; DMA protocol/parser state is snapshotted. EmuTOS partition boot acceptance is pending.

- The first 2 KiB and I/O space are Supervisor-only. User accesses raise the 68000 bus-error exception with the failing address, direction, and function code. The first eight bytes initially shadow the beginning of ROM for reset vectors; a low-vector write removes that overlay. Unpopulated RAM outside the selected profile reads as open bus.
- The Shifter renders Low (320×200×16), Medium (640×200×4), and High (640×400 monochrome) planar data into a 640×400 framebuffer. As on the real colour monitor the picture is 4:3 in every mode, so medium-resolution pixels are 2.4 times taller than wide. Screen base is aligned to 256 bytes. HBL/VBL pending state feeds IPL 2/4.
- The shared MC68901 provides GPIP edge detection, enable/pending/mask/in-service registers, software/automatic EOI, 16-level priority ordering, timers A–D, and an asynchronous USART. Timer D clocks the USART; supported formats include 5–8 data bits, parity, and one or two stop bits. RS-232 RX/TX uses the common serial panel and peripherals; DCD/CTS/RI map to active-low GPIP1/2/6, and active-low RTS/DTR come from YM2149 port A bits 3/4. Tests cover 9600 baud, character timing, parity errors, interrupts, line polarity, and backward-compatible MFP snapshots. Timer C is testable at 200 Hz. The 2.4576 MHz MFP clock conversion preserves its fractional remainder.
- YM2149 is selected/read at `$FF8800` and written at `$FF8802`. Port A selects the floppy side (bit 0 inverted: 1 = side 0) and the active-low drive A/B lines. PCM samples are delivered to WinMM and can be saved as WAV, following the user's audio settings.
- IKBD reset requires the complete `80 01` command and replies with `F0`. The host keyboard map sends Atari physical scan codes for letters, digits, keypad, function keys, modifiers, navigation, and punctuation. IKBD parses parameterized commands without treating their parameters as commands; supported command handling includes mouse mode/action controls and position query, joystick event/interrogation/query modes, and the six-byte BCD clock set/read commands. The clock advances from machine cycles. Absolute-mouse limits/reporting semantics remain incomplete. The separate MIDI ACIA has local register state but no host MIDI connection.
- The Centronics printer uses YM2149 port B for data and active-low port A bit 5 for strobe; GPIP0 reports active-high busy when no printer is attached or its bounded capture buffer is full. Captured bytes feed the shared printer panel and printout preview. Live desktop-print verification remains pending.
- The host mouse over the screen drives the IKBD mouse while the machine runs: relative motion only, both buttons, scaled to the Shifter resolution. The ST mouse has no absolute position, so when the host pointer enters the picture the guest pointer is first run into the bottom-right corner and then moved under it. It can drift again after a resolution change or when a program applies its own mouse scaling; leaving and entering the picture realigns it.
- There is no blitter: `$FF8A00–$FF8A3F` raises a bus error, which is how TOS detects its absence.
- `.st` and `.msa` disks are validated and held in memory. DMA reads/writes sectors through `$FF8604–$FF860D`; eject writes dirty sectors through `MediaFileVersion` and writable media is claimed via `MediaLocks`. Save states include a byte copy of the inserted disk and controller transfer state, without serializing host file/interface objects.
- The generic `IEmulatorRuntimeController` disk insert/eject methods expose floppy drive index 0 and ACSI drive index 1 to the standard MCP media route.

## Limits

This is instruction-level hardware modeling; CPU bus arbitration, wait states, raster effects, and MFP timer phases are not cycle-exact. The shifter does not model overscan or mid-line frequency changes. IKBD absolute mouse limits/reporting semantics are incomplete. MIDI is not routed to the host. The USART adapter advances characters at Timer-D baud clocks; it models completed frames rather than continuous line samples, so baud mismatch and break timing are approximate. The MFP 1.5-stop-bit mode is represented by the shared integer stop-bit setting and is not exact; BREAK is not modeled. ACSI is command-level and its EmuTOS partition boot compatibility has not been checked; Blitter/STE hardware is absent. The debugger covers the 24-bit address space. Boot compatibility depends on a local ROM; EmuTOS 192 KiB boots to the GEM desktop with menu and mouse pointer, original TOS has not been checked.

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
- [Atari Compendium, IKBD protocol and scan codes](https://info-coach.fr/atari/software/_development/Atari-Compendium.pdf#page=306)
- [MC68901 MFP overview](https://temlib.org/AtariForumWiki2018/index.php/MFP_MK68901)\n- [MC68901 Motorola datasheet](https://bitsavers.trailing-edge.com/components/motorola/68000/MC68901_Multi-Function_Peripheral_Jan84.pdf)\n- [Motorola AN896A: serial I/O and timer configuration](https://www.bitsavers.org/components/motorola/_appNotes/AN-0896A_Serial_IO_Timer_and_Interface_capabilities_of_the_MC68901_%5BMotorola_1984_10p%5D.pdf)
- [Floppy and DMA programming](https://info-coach.fr/atari/documents/_mydoc/FD-HD_Programming.pdf)
- [ACSI protocol and DMA](https://www.temlib.org/AtariForumWiki/index.php/ACSI)
- [ICD extended ACSI commands](https://github-wiki-see.page/m/atarijookie/ce-atari/wiki/ACSI-SCSI-CosmosEx-Commands)
- [ICD 11-byte group-1 packet example](https://www.exxosforum.co.uk/forum/viewtopic.php?start=30&t=5913)
- [MSA floppy image format](https://info-coach.fr/atari/documents/_mydoc/FD_Image_File_Format.pdf)
- [EmuTOS releases](https://github.com/emutos/emutos/releases)

Related implementation plan: [04-atari-st.md](plans/m68000/04-atari-st.md). Machine inventory: [machines-roadmap.md](machines-roadmap.md). Capability tracking: [machine-capabilities-checklist.json](machine-capabilities-checklist.json).
