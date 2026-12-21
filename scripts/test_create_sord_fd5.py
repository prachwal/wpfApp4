import importlib.util
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

SCRIPT = Path(__file__).with_name("create-sord-fd5.py")
spec = importlib.util.spec_from_file_location("create_sord_fd5", SCRIPT)
fd5 = importlib.util.module_from_spec(spec)
spec.loader.exec_module(fd5)


class Fd5ImageTests(unittest.TestCase):
    def test_format_and_file_layout(self):
        image = fd5.format_disk()
        self.assertEqual(len(image), 163840)
        self.assertEqual(image[0x1C:0x26], bytes.fromhex("28 00 00 01 00 10 00 80 02 00"))
        self.assertEqual(image[:256], image[7 * 256:8 * 256])
        self.assertEqual(image[8 * 256 + 196:8 * 256 + 198], b"\xff\xff")
        fd5.add_test_file(image)
        self.assertEqual(fd5.read_test_file(image), b"        HELLO\r")
        self.assertEqual(image[8 * 256 + 196:8 * 256 + 198], b"\xfd\xff")

    def test_invalid_allocation_is_rejected(self):
        image = fd5.format_disk()
        fd5.add_test_file(image)
        image[8 * 256 + 196] = 0xff
        with self.assertRaises(ValueError):
            fd5.read_test_file(image)

    def test_cli_creates_and_never_overwrites(self):
        with tempfile.TemporaryDirectory() as directory:
            output = Path(directory) / "test.fd5"
            subprocess.run([sys.executable, str(SCRIPT), str(output)], check=True, capture_output=True)
            original = output.read_bytes()
            self.assertEqual(fd5.read_test_file(original), fd5.TEST_DATA)
            result = subprocess.run([sys.executable, str(SCRIPT), str(output)], capture_output=True)
            self.assertNotEqual(result.returncode, 0)
            self.assertEqual(output.read_bytes(), original)


if __name__ == "__main__":
    unittest.main()
