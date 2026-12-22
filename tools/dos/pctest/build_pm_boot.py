"""Build a disposable 1.44 MB boot image for the self-contained PMODE tests."""

import argparse
import pathlib
import struct
import subprocess
import sys
import tempfile

LOAD_SEGMENT = 0x1000
MARKER = b'AT286CFG'
HERE = pathlib.Path(__file__).resolve().parent
ASSEMBLER = HERE.parents[1] / 'asm/assemble.py'


def build_image(exe, boot):
    if len(exe) < 28 or exe[:2] != b'MZ':
        raise ValueError('Expected an MZ executable')
    h = struct.unpack_from('<14H', exe)
    _, last, pages, relocations, paragraphs, _, _, ss, sp, _, ip, cs, table, _ = h
    size = (pages - 1) * 512 + (last or 512)
    header = paragraphs * 16
    if not pages or last > 511 or not 28 <= header <= size <= len(exe):
        raise ValueError('Invalid MZ size')
    if table < 28 or table + relocations * 4 > header:
        raise ValueError('Invalid MZ relocation table')
    body = bytearray(exe[header:size])
    sectors = (len(body) + 511) // 512
    if not 1 <= sectors <= 17 or cs * 16 + ip >= len(body):
        raise ValueError('Program must fit in the first floppy track')
    for i in range(relocations):
        offset, segment = struct.unpack_from('<HH', exe, table + i * 4)
        pos = segment * 16 + offset
        if pos + 2 > len(body):
            raise ValueError('Relocation outside image')
        value = struct.unpack_from('<H', body, pos)[0]
        struct.pack_into('<H', body, pos, (value + LOAD_SEGMENT) & 0xffff)
    if boot.count(MARKER) != 1 or len(boot) > 510:
        raise ValueError('Invalid boot template')
    sector = bytearray(boot.ljust(512, b'\0'))
    config = sector.index(MARKER) + len(MARKER)
    if config + 10 > len(boot):
        raise ValueError('Truncated boot configuration')
    struct.pack_into('<HHHHBB', sector, config, LOAD_SEGMENT + cs, ip,
                     LOAD_SEGMENT + ss, sp, sectors, 0)
    sector[510:512] = b'\x55\xaa'
    image = bytearray(1440 * 1024)
    image[:512] = sector
    image[512:512 + len(body)] = body
    return image


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('exe', type=pathlib.Path, help='PMODE.EXE or PMODE2.EXE')
    parser.add_argument('-o', '--output', type=pathlib.Path, required=True, help='new image path')
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as directory:
        boot = pathlib.Path(directory) / 'boot.bin'
        subprocess.run([sys.executable, str(ASSEMBLER), '80286', str(HERE / 'pm_boot.asm'),
                        '-o', str(boot)], check=True)
        image = build_image(args.exe.read_bytes(), boot.read_bytes())
    with args.output.open('xb') as output:
        output.write(image)


if __name__ == '__main__':
    main()
