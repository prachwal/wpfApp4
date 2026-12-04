# mcgatest

Bootable 720 KB floppy that exercises the MCGA of the IBM PS/2 Model 25/30 (`ibm-ps2-25`, `ibm-ps2-30` presets). No DOS.
8086 instructions only (GNU as, `.arch i8086`). The boot sector loads 8 more sectors with INT 13h and then shows seven
screens (the last two need the option ROM of `tools/mcgabios`). Modes 11h and 13h are set straight through the ports from IBM PS/2 Model 25 Technical Reference (memory controller
index 10h at 3D4h/3D5h, 3D8h, 3D9h, 3DDh, DAC 3C8h/3C9h), as described in `docs/emulation/pc-mcga.md`; the other modes use INT 10h.

## Build

Needs `as`, `ld`, `xxd` in WSL. The image goes outside the repository (default `/tmp`):

    wsl -e sh tools/mcgatest/build.sh /tmp/mcgatest
    # -> /tmp/mcgatest/mcgatest.img (737280 B, 55 AA at offset 510)

Git Bash rewrites `/tmp` to a Windows path; run it from PowerShell, or set `MSYS_NO_PATHCONV=1`.

## Run in WpfApp4

1. `machine_configure` `load` preset `ibm-ps2-30` (or `ibm-ps2-25`) on a PC machine, then `apply`.
2. `emulator_media` `disk_insert`, drive A, file `mcgatest.img` (copy it where the app can read it).
3. `emulator_control` `power`/`start`; the BIOS boots from A.

Keys: any key = next screen, `1`-`7` = jump. Graphics screens show N white bars at the top left, N = screen number - 1.

| # | Mode | Expected picture |
|---|---|---|
| 1 | text 80x25 (3) | title, 16 rows "FOREGROUND COLOUR 0..F" each in its own colour, a row of 16 background swatches (blink off) |
| 2 | CGA 4, 320x200x4 | 1 bar, 2 px frame on all four edges, four vertical bands (colours 0,1,2,3 left to right; band 0 is the background) |
| 3 | CGA 6, 640x200x2 | 2 bars, frame (white: the screen sets 3D8h = 18h after the BIOS, whose 1Eh would make the foreground grey, B&W bit), checkerboard of 8x8 squares inside a black margin |
| 4 | MCGA 11h, 640x480x2 | 3 bars, frame on all four edges of the 640x480 picture (check nothing is cut off), checkerboard of 8x8 squares, geometry markers: a one-pixel row on line 239 (the frame is lines 0-1 and 478-479) and a one-pixel column at x = 319 (frame columns 0-1 and 638-639). The picture must be 640x480 shown 1:1 (the capture is 640x480) |
| 5 | MCGA 13h, 320x200x256 | 4 bars (the capture is 640x400: every PEL 2x2), frame, 16x16 grid of 256 colours (index = row*16+column) from the DAC gradient: R=(i>>5)*9, G=((i>>2)&7)*9, B=(i&3)*21; cell 255 is white |
| 6 | MCGA 11h by INT 10h AX=0011h | as screen 4 without the checkerboard, 5 bars, drawn with INT 10h AH=0Ch (frame 2 px, markers on line 239 and column 319). Only with the option ROM (`wsl -e sh tools/mcgabios/build.sh`, file `roms/ibm-mcga/mcgabios-8086.bin`); without it the BIOS does not know mode 11h |
| 7 | MCGA 13h by INT 10h AX=0013h | 6 bars, frame, 16 swatches of 15x40 px at y = 40 with palette addresses 0-15 (Figure 1-51 colours; address 0 is black) |

Screens 4 and 5 also load the horizontal and vertical CRTC registers of the TR initialization table (Figure 1-49, columns "11" and "13": index 04h-07h, 09h and the sync polarity at index 12h), because the generic BIOS leaves 6845 values there that the MCGA monitor could not lock to. Mode 11h then gets 480 lines (525 in all, negative vertical sync), mode 13h 400 lines (449 in all). The status register 3DAh and IRQ2 follow these registers.

Each screen first restores 3DDh, index 10h and the DAC (palette addresses 0-15 from TR Figure 1-51), so the order does not matter.
