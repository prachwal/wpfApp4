"""Create a new, single-sided Sord M5 FD-5 disk containing TEST.

The layout follows the FD-5 ROM's format routine (1653h–16D8h) and a
single-sector sequential file written by BASIC-F. See the FD-5 boot notes.
"""

import argparse
from pathlib import Path

SECTOR_SIZE = 256
SECTOR_COUNT = 40 * 16
DATA_SECTOR = 98
TEST_DATA = b"        HELLO\r"


def format_disk():
    image = bytearray(SECTOR_COUNT * SECTOR_SIZE)
    # Default geometry and allocation ranges from the FD-5 ROM (1705h).
    header = memoryview(image)[:SECTOR_SIZE]
    header[0x1C:0x26] = bytes((40, 0, 0, 1, 0, 16, 0, 0x80, 2, 0))
    for offset, value in ((0x26, 13), (0x29, 29), (0x2C, 68),
                          (0x2F, 8), (0x32, 12), (0x35, 30), (0x38, 639)):
        header[offset:offset + 3] = value.to_bytes(3, "little")
    image[7 * SECTOR_SIZE:8 * SECTOR_SIZE] = header
    # The formatter initializes the first 98 allocation entries to FFFEh.
    for sector in range(8, 13):
        for index in range(128):
            entry = (sector - 8) * 128 + index
            offset = sector * SECTOR_SIZE + index * 2
            image[offset:offset + 2] = b"\xfe\xff" if entry < DATA_SECTOR else b"\xff\xff"
    return image


def add_test_file(image):
    # A 68-byte directory entry for a one-sector sequential output file.
    entry = 13 * SECTOR_SIZE
    image[entry:entry + 6] = b"\x01\x04TEST"
    for offset, value in ((0x2F, DATA_SECTOR), (0x32, 1), (0x38, DATA_SECTOR),
                          (0x3B, len(TEST_DATA)), (0x3D, DATA_SECTOR)):
        image[entry + offset:entry + offset + 2] = value.to_bytes(2, "little")
    # FFFDh marks the final sector of the file.
    fat = 8 * SECTOR_SIZE + DATA_SECTOR * 2
    image[fat:fat + 2] = b"\xfd\xff"
    start = DATA_SECTOR * SECTOR_SIZE
    image[start:start + len(TEST_DATA)] = TEST_DATA


def read_test_file(image):
    if len(image) != SECTOR_COUNT * SECTOR_SIZE:
        raise ValueError("Invalid FD-5 image size")
    entry = 13 * SECTOR_SIZE
    if image[entry:entry + 6] != b"\x01\x04TEST":
        raise ValueError("TEST directory entry missing")
    sector = int.from_bytes(image[entry + 0x38:entry + 0x3A], "little")
    length = int.from_bytes(image[entry + 0x3B:entry + 0x3D], "little")
    if not 30 <= sector < SECTOR_COUNT or length > SECTOR_SIZE:
        raise ValueError("Invalid TEST extent")
    fat = 8 * SECTOR_SIZE + sector * 2
    if image[fat:fat + 2] != b"\xfd\xff":
        raise ValueError("Invalid TEST allocation")
    start = sector * SECTOR_SIZE
    return bytes(image[start:start + length])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="new .fd5 image path")
    args = parser.parse_args()
    image = format_disk()
    add_test_file(image)
    if read_test_file(image) != TEST_DATA:
        raise ValueError("Verification failed")
    with args.output.open("xb") as output:
        output.write(image)
    if read_test_file(args.output.read_bytes()) != TEST_DATA:
        raise ValueError("Readback failed")
    print(f"Created {args.output} with TEST ({len(TEST_DATA)} bytes)")


if __name__ == "__main__":
    main()
