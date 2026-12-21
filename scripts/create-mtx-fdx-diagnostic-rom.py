"""Create a local FDX E435 diagnostic ROM for booting a Type 07 disk."""

import argparse
import hashlib
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
SOURCE_SHA256 = '7733ad176de916c5b738dfdfeb0ed2251256afbfc18f94af329cc27c0ae82f39'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, default=ROOT / 'roms/mtx/fdx-e435.rom')
    parser.add_argument('--output', type=Path, default=ROOT / 'roms/mtx/fdx-diagnostic.rom')
    args = parser.parse_args()
    rom = bytearray(args.source.read_bytes())
    if hashlib.sha256(rom).hexdigest() != SOURCE_SHA256:
        parser.error('Source is not the verified E435 ROM.')
    # Select Type 07 at startup and exchange the READY branch for diagnosis.
    rom[0x273] = 0x07
    rom[0x1345] = 0xc2
    with args.output.open('xb') as output:
        output.write(rom)
    print(f'Created {args.output}')


if __name__ == '__main__':
    main()
