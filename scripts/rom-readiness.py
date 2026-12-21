#!/usr/bin/env python3
"""Reports whether the local (never committed) roms/ tree holds the firmware each machine needs.

The file names and sizes mirror the constants the emulator sessions read:

  amiga      Modules/Amiga/Services/AmigaEmulatorSession.cs
  applelisa  Modules/AppleLisa/Services/AppleLisaEmulatorSession.cs (boot_h.rom, 16 KiB)
  atarist    Modules/AtariSt/Services/AtariStEmulatorSession.cs (RomFileNames)
  c128       Modules/C128/Services/C128EmulatorSession.cs (also requires C64 ROMs)
  macintosh  Emu.Machines.Macintosh/MacintoshProfile.cs
  megadrive  Modules/MegaDrive/Services (cartridge only, no BIOS)
  pc         Modules/Pc/Services/PcEmulatorSession.cs (BiosFile, AtBiosFile, Bios386File, VGA/EGA option ROMs)
  sinclairql Modules/SinclairQl/Services/SinclairQlEmulatorSession.cs (SinclairQlBus.RomLength)
  x68000     Modules/X68000/Services/X68000EmulatorSession.cs (iplrom.dat, cgrom.dat)

Nothing is downloaded. Every missing entry names who must supply it and under which licence.
Exit code: 0 when free images and supplied files match their checks, 1 otherwise.
User-supplied (copyrighted) images that are absent are reported but do not fail the run.
"""
import pathlib
import sys
import zlib

ROOT = pathlib.Path(__file__).resolve().parents[1]
ROMS = ROOT / 'roms'

# Reference dumps identified in the MAME catalogs. Other revisions may differ.
REFERENCE_CRC32 = {
    'sordm5/fd5.rom': 0x7263BBC5,  # sordfd5.rom
    'coco/rs232.rom': 0xD990E1F9,  # Deluxe RS-232 26-2226
}

FREE, USER, CARTRIDGES = 'free', 'user', 'cartridges'

# (machine, relative file, accepted sizes, kind, note)
FIRMWARE = [
    ('amiga', 'amiga/kick13.rom', [256 * 1024, 512 * 1024], USER, 'Kickstart 1.3; personal dump. Free alternative: EmuTOS below'),
    ('amiga', 'amiga/kick204.rom', [512 * 1024], USER, 'Kickstart 2.04; personal dump'),
    ('amiga', 'amiga/open-firmware/EmuTOS-1.4/contents/emutos-amiga-rom-1.4/emutos-amiga.rom', [256 * 1024, 512 * 1024], FREE, 'EmuTOS 1.4, GPL-2.0'),
    ('applelisa', 'applelisa/boot_h.rom', [16 * 1024], USER, 'Lisa boot ROM; personal dump (no free replacement exists)'),
    ('apple2', 'apple2/apple2.rom', [8 * 1024], USER, 'Apple II ROM; personal dump (diagnostic fallback is built in)'),
    ('atarist', 'atarist/etos192k.img', [192 * 1024], FREE, 'EmuTOS, GPL-2.0'),
    ('bbcmicro', 'bbcmicro/os.rom', [16 * 1024], USER, 'BBC MOS; personal dump'),
    ('bbcmicro', 'bbcmicro/basic.rom', [16 * 1024], USER, 'BBC BASIC; personal dump'),
    ('bbcmicro', 'bbcmicro/dfs8271.rom', [16 * 1024], USER, 'Optional 8271 DFS; personal dump'),
    ('bbcmicro', 'bbcmicro/tube6502.rom', [2048], USER, 'Optional 6502 Tube bootstrap; personal dump'),
    ('c128', 'c128/basic.rom', [32 * 1024], USER, 'C128 BASIC ROM; personal dump'),
    ('c128', 'c128/system.rom', [16 * 1024], USER, 'C128 system ROM; personal dump'),
    ('c128', 'c128/chargen.rom', [8 * 1024], USER, 'C128 character ROM; personal dump'),
    ('c128', 'c128/1571.rom', [32 * 1024], USER, 'Optional 1571 drive ROM for physical disk emulation; personal dump'),
    ('c128', 'c64/c64-basic.bin', [8 * 1024], USER, 'C64 BASIC ROM for C128 C64 mode; personal dump'),
    ('c128', 'c64/c64-kernal.bin', [8 * 1024], USER, 'C64 KERNAL ROM for C128 C64 mode; personal dump'),
    ('macintosh', 'macintosh/mac-512k.rom', [64 * 1024], USER, 'Mac 512K ROM; personal dump'),
    ('macintosh', 'macintosh/mac-plus.rom', [128 * 1024], USER, 'Mac Plus ROM; personal dump'),
    ('msx2', 'msx/cbios_main_msx2.rom', [32 * 1024, 48 * 1024], FREE, 'C-BIOS MSX2 main ROM, BSD-2-Clause'),
    ('msx2', 'msx/cbios_logo_msx2.rom', [16 * 1024], FREE, 'C-BIOS MSX2 logo ROM, BSD-2-Clause'),
    ('msx2', 'msx/cbios_sub.rom', [16 * 1024], FREE, 'C-BIOS MSX2 sub-ROM, BSD-2-Clause'),
    ('mtx', 'mtx/os.rom', [8 * 1024], USER, 'MTX OS; personal dump'),
    ('mtx', 'mtx/paged.rom', [8 * 1024, 16 * 1024], USER, 'MTX paged ROMs; personal dump'),
    ('mtx', 'mtx/sdx.rom', [8 * 1024], USER, 'Optional SDX ROM; personal dump'),
    ('mtx', 'mtx/fdx.rom', [8 * 1024], USER, 'Optional FDX bootstrap; personal dump'),
    ('sordm5', 'sordm5/bios.rom', [8 * 1024], USER, 'Sord M5 BIOS; personal dump'),
    ('sordm5', 'sordm5/fd5.rom', [16 * 1024], USER, 'Optional FD-5 ROM; personal dump'),
    ('sordm5', 'sordm5/si5.rom', [8 * 1024], USER, 'Optional SI-5 ROM; personal dump'),
    ('coco', 'coco/rs232.rom', [4 * 1024], USER, 'Optional Deluxe RS-232 Program Pak ROM; personal dump'),
    ('pc', 'ibm-pc-5150/ibm-pc-5150-glabios.rom', [8 * 1024], FREE, 'GLaBIOS, open source'),
    ('pc', 'ibm-pc-at-5170/ibm-pc-at-5170-bios.rom', [64 * 1024], USER, 'IBM AT 5170 BIOS; personal dump'),
    ('pc', 'ibm-pc-386/BIOS-bochs-legacy.bin', [64 * 1024], FREE, 'Bochs legacy BIOS, LGPL-2.1'),
    ('pc', 'ibm-vga/vgabios-lgpl-8086.bin', [32 * 1024, 36 * 1024, 40 * 1024], FREE, 'Bochs VGABIOS, LGPL-2.1'),
    ('pc', 'ibm-ega/ibm-ega-option.rom', [16 * 1024, 32 * 1024], USER, 'EGA card option ROM; personal dump'),
    ('sinclairql', 'sinclairql/ql_js.rom', [48 * 1024], USER, 'JS ROM; personal dump. Local file currently holds Minerva 1.98'),
    ('sinclairql', 'sinclairql/ql_mg.rom', [48 * 1024], USER, 'MG ROM; personal dump. Local file currently holds Minerva 1.98'),
    ('svi', 'svi/bios.rom', [32 * 1024], USER, 'SVI BIOS; personal dump'),
    ('svi', 'svi/svi806.rom', [4096], USER, 'Optional SV-806 character ROM; personal dump'),
    ('x68000', 'x68000/iplrom.dat', [128 * 1024], USER, 'Sharp IPL ROM; personal dump'),
    ('x68000', 'x68000/cgrom.dat', [768 * 1024], USER, 'Sharp CGROM; personal dump'),
    ('zx80', 'zx80/zx80.rom', [4096], USER, 'ZX80 4 KB ROM; personal dump (no free redistribution)'),
    ('zx81', 'zx81/zx81.rom', [8192], USER, 'ZX81 8 KB ROM; personal dump (no free redistribution)'),
]

# Machines that need a local cartridge image to boot at all.
CARTS = [
    ('gameboy', ['.gb', '.gbc']),
    ('megadrive', ['.bin', '.md', '.gen']),
    ('nes', ['.nes']),
]

# Boot media that is useful for a stage but is not part of the firmware set: reported, never blocking.
MEDIA = [
    ('applelisa', 'applelisa/blu400/BLU090_400k.dc42', [419328],
     'BLU 0.90 disk utility, 400K Disk Copy 4.2 (Sigma Seven Systems, free of charge)'),
]


def size_label(sizes):
    return '/'.join(f'{s // 1024} KiB' if s >= 1024 else f'{s} B' for s in sizes)


def report_media():
    for machine, relative, sizes, note in MEDIA:
        path = ROMS / relative
        if not path.is_file():
            print(f'{machine} media:\n  absent  {relative}  ({size_label(sizes)}) - {note}')
            continue
        size = path.stat().st_size
        state = 'ok' if size in sizes else f'BAD SIZE {size} B'
        print(f'{machine} media:\n  {state}  {relative} - {note}')


def main():
    failed = 0
    current = None
    counts = {}
    for machine, relative, sizes, kind, note in FIRMWARE:
        if machine != current:
            current = machine
            counts = {FREE: [0, 0], USER: [0, 0]}
            print(f'{machine}:')
        path = ROMS / relative
        counts[kind][1] += 1
        if not path.is_file():
            print(f'  MISSING  {relative}  ({size_label(sizes)}, {kind}) - {note}')
            if kind == FREE:
                failed += 1
            continue
        size = path.stat().st_size
        if size not in sizes:
            print(f'  BAD SIZE {relative}  is {size} B, expected {size_label(sizes)} - {note}')
            failed += 1
            continue
        if relative in REFERENCE_CRC32:
            crc = zlib.crc32(path.read_bytes())
            expected = REFERENCE_CRC32[relative]
            if crc != expected:
                print(f'  UNKNOWN CRC32 {relative}  {crc:08X}, reference {expected:08X} - check ROM revision')
                failed += 1
                continue
        counts[kind][0] += 1
        checksum = f', CRC32 {REFERENCE_CRC32[relative]:08X}' if relative in REFERENCE_CRC32 else ''
        print(f'  ok       {relative}  ({size} B, {kind}{checksum})')

    for machine, extensions in CARTS:
        directory = ROMS / machine
        files = [p for p in directory.rglob('*') if p.suffix.lower() in extensions] if directory.is_dir() else []
        state = 'ok' if files else 'MISSING'
        print(f'{machine}:\n  {state}    cartridge image ({", ".join(extensions)}) under roms/{machine}/ - {len(files)} found')
        if not files:
            failed += 1

    report_media()

    print(f'\n{failed} blocking gap(s). Free images must be present; user-supplied dumps come from personal hardware.')
    return 1 if failed else 0


if __name__ == '__main__':
    sys.exit(main())
