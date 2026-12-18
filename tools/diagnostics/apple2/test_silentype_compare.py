from pathlib import Path
import tempfile
import unittest

import silentype_compare


class SilentypeCompareTests(unittest.TestCase):
    def test_binary_raster_preserves_whitespace_pixels(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "image.pgm"
            path.write_bytes(b"P5\n# test\n2 1\n255\n" + bytes((10, 32)))
            width, height, density = silentype_compare.read_pgm(path)
            self.assertEqual((width, height), (2, 1))
            self.assertEqual(density, [1 - 10 / 255, 1 - 32 / 255])

    def test_recovers_translation_and_density(self):
        width, height = 20, 20
        reference = bytes((x * 17 + y * 31 + x * y * 7) % 256
                          for y in range(height) for x in range(width))
        shifted = bytearray([255] * (width * height))
        for y in range(height - 1):
            for x in range(width - 1):
                shifted[(y + 1) * width + x + 1] = reference[y * width + x]
        with tempfile.TemporaryDirectory() as directory:
            first, second = Path(directory) / "reference.pgm", Path(directory) / "measured.pgm"
            header = b"P5\n20 20\n255\n"
            first.write_bytes(header + reference)
            second.write_bytes(header + shifted)
            dx, dy, gain, offset, rms = silentype_compare.compare(first, second, radius=2)
            self.assertEqual((dx, dy), (1, 1))
            self.assertAlmostEqual(gain, 1)
            self.assertAlmostEqual(offset, 0)
            self.assertAlmostEqual(rms, 0, places=7)


if __name__ == "__main__":
    unittest.main()
