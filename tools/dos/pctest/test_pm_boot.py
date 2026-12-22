"""Tests for the PMODE boot image builder using synthetic MZ data."""

import struct
import unittest

from build_pm_boot import LOAD_SEGMENT, MARKER, build_image


def mz_image():
    header = bytearray(32)
    struct.pack_into('<14H', header, 0, 0x5a4d, 48, 1, 1, 2, 0, 0xffff,
                     0, 0xfffe, 0, 0, 0, 28, 0)
    struct.pack_into('<HH', header, 28, 2, 0)
    return header + bytearray(16)


class BootImageTests(unittest.TestCase):
    def test_relocation_and_boot_configuration(self):
        boot = b'\x90' + MARKER + bytes(10)
        image = build_image(mz_image(), boot)
        self.assertEqual(len(image), 1440 * 1024)
        self.assertEqual(image[510:512], b'\x55\xaa')
        self.assertEqual(struct.unpack_from('<HHHHBB', image, 1 + len(MARKER)),
                         (LOAD_SEGMENT, 0, LOAD_SEGMENT, 0xfffe, 1, 0))
        self.assertEqual(struct.unpack_from('<H', image, 514)[0], LOAD_SEGMENT)

    def test_rejects_bad_relocation_and_template(self):
        bad = mz_image()
        struct.pack_into('<H', bad, 28, 16)
        with self.assertRaisesRegex(ValueError, 'Relocation outside'):
            build_image(bad, MARKER + bytes(10))
        with self.assertRaisesRegex(ValueError, 'Invalid boot template'):
            build_image(mz_image(), bytes(32))

    def test_rejects_non_mz_and_truncation(self):
        for data in (b'', b'not an exe', mz_image()[:-1]):
            with self.subTest(data=data), self.assertRaises(ValueError):
                build_image(data, MARKER + bytes(10))


if __name__ == '__main__':
    unittest.main()
