import contextlib
import importlib.util
import io
import pathlib
import tempfile
import unittest
from unittest.mock import patch


spec = importlib.util.spec_from_file_location('rom_readiness', pathlib.Path(__file__).with_name('rom-readiness.py'))
readiness = importlib.util.module_from_spec(spec)
spec.loader.exec_module(readiness)


class ReferenceCrcTests(unittest.TestCase):
    def test_reference_values(self):
        self.assertEqual(readiness.REFERENCE_CRC32['sordm5/fd5.rom'], 0x7263BBC5)
        self.assertEqual(readiness.REFERENCE_CRC32['coco/rs232.rom'], 0xD990E1F9)

    def test_reference_match_and_mismatch(self):
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            rom = root / 'test.rom'
            with patch.multiple(readiness, ROMS=root, FIRMWARE=[('test', 'test.rom', [9], readiness.USER, '')],
                                REFERENCE_CRC32={'test.rom': 0xCBF43926}, CARTS=[], MEDIA=[]):
                for data, expected in ((b'123456789', 0), (b'123456780', 1)):
                    rom.write_bytes(data)
                    with contextlib.redirect_stdout(io.StringIO()) as output:
                        self.assertEqual(readiness.main(), expected)
                    self.assertEqual('UNKNOWN CRC32' in output.getvalue(), expected == 1)


if __name__ == '__main__':
    unittest.main()
