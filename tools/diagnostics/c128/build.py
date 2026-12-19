"""Build the C128 VDC ready probe as a loadable PRG."""
import argparse
from pathlib import Path
import subprocess
import sys
import tempfile


def build(output, block=False, count=False, access=False, write_sweep=False, block_cycles=False):
    here = Path(__file__).resolve().parent
    assembler = here.parents[1] / 'asm' / 'assemble.py'
    with tempfile.TemporaryDirectory() as directory:
        binary = Path(directory) / 'probe.bin'
        source = 'vdc-block-cycles.asm' if block_cycles else 'vdc-write-sweep.asm' if write_sweep else 'vdc-access.asm' if access else 'vdc-block-count.asm' if count else 'vdc-block-ready.asm' if block else 'vdc-ready.asm'
        subprocess.run([sys.executable, str(assembler), '6502', str(here / source),
                        '-o', str(binary)], check=True)
        image = binary.read_bytes()
    # The assembler emits bytes from address zero up to the final ORG.
    assert image[0x1C01:0x1C0D] == bytes.fromhex('0b1c0a009e37343234000000')
    if block_cycles:
        assert image[0x2000:0x20A0] == bytes([0xEA]) * 160
        assert image[0x2200:0x22A0] == bytes([0xEA]) * 160
    elif not count and not access and not write_sweep:
        sled, length = (0x2000, 160) if block else (0x1F00, 32)
        assert image[sled:sled + length] == bytes([0xEA]) * length
    output.write_bytes(bytes.fromhex('011c') + image[0x1C01:])


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('output', type=Path)
    group = parser.add_mutually_exclusive_group()
    group.add_argument('--block', action='store_true', help='build the block fill/copy timing probe')
    group.add_argument('--count', action='store_true', help='build the block address increment probe')
    group.add_argument('--access', action='store_true', help='build the VRAM access probe')
    group.add_argument('--write-sweep', action='store_true', help='build the unguarded VRAM write sweep')
    group.add_argument('--block-cycles', action='store_true', help='build the two-phase block timing probe')
    args = parser.parse_args()
    build(args.output, args.block, args.count, args.access, args.write_sweep, args.block_cycles)
