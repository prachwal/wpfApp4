import hashlib
import struct
import tempfile
import unittest
from pathlib import Path

import install


def make_image(path):
    data = bytearray(2049 * 512)
    data[510:512] = b"\x55\xaa"
    data[0x1BE + 4] = 1
    struct.pack_into("<II", data, 0x1BE + 8, 1, 2048)
    struct.pack_into("<HBHBHHBH", data, 512 + 11, 512, 1, 1, 2, 64, 2048, 0xF8, 6)
    for offset in (1024, 1024 + 6 * 512):
        data[offset:offset + 3] = b"\xf8\xff\xff"
    path.write_bytes(data)
    fat = install.Fat(path)
    games = fat.mkdir(0, install.short_name("GAMES"))
    pop = fat.mkdir(games, install.short_name("POP"))
    fat.put_file(pop, install.short_name("PRINCE.EXE"), b"fixture")
    fat.put_file(pop, install.short_name("SETUP.EXE"), b"fixture")
    fat.save()


class InstallTests(unittest.TestCase):
    def test_new_copy_only_and_crlf(self):
        with tempfile.TemporaryDirectory() as tmp:
            source, output = Path(tmp) / "source.img", Path(tmp) / "output.img"
            make_image(source)
            before = hashlib.sha256(source.read_bytes()).digest()
            self.assertEqual(["POP"], install.install(source, output))
            self.assertEqual(before, hashlib.sha256(source.read_bytes()).digest())
            fat = install.Fat(output)
            games = install.directory(fat, 0, "GAMES")
            self.assertIsNotNone(fat.find(games, install.short_name("POP.BAT")))
            self.assertIsNotNone(fat.find(games, install.short_name("GAMEMODE.BAT")))
            self.assertIn(b"\r\n", (install.HERE / "POP.BAT").read_text().replace("\n", "\r\n").encode())
            with self.assertRaises(ValueError):
                install.install(source, output)

    def test_incomplete_game_is_rejected_before_output(self):
        with tempfile.TemporaryDirectory() as tmp:
            source, output = Path(tmp) / "source.img", Path(tmp) / "output.img"
            make_image(source)
            fat = install.Fat(source)
            games = install.directory(fat, 0, "GAMES")
            fat.mkdir(games, install.short_name("MI2"))
            fat.save()
            with self.assertRaisesRegex(ValueError, "Incomplete game"):
                install.install(source, output)
            self.assertFalse(output.exists())


if __name__ == "__main__":
    unittest.main()
