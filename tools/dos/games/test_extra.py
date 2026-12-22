import hashlib
import json
import tempfile
import unittest
from pathlib import Path

import extra_scenarios
import install
from test_install import make_image


class ExtraTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.extra = self.root / "extra"
        self.extra.mkdir()
        (self.extra / "INDY").mkdir()
        (self.extra / "INDY" / "INDY.EXE").write_bytes(b"synthetic executable")
        (self.extra / "INDY" / "DATA").mkdir()
        (self.extra / "INDY" / "DATA" / "TEST.DAT").write_bytes(b"synthetic data")
        self.manifest = self.extra / "games.json"
        self.manifest.write_text(json.dumps([{
            "id": "INDY", "executable": "INDY.EXE", "arguments": ["/E"], "expectedText": "TEST OK"
        }]), encoding="utf-8")

    def test_install_and_scenario(self):
        source, dest = self.root / "source.img", self.root / "new.img"
        make_image(source)
        original = hashlib.sha256(source.read_bytes()).digest()
        self.assertEqual(["POP", "INDY"], install.install(source, dest, self.extra))
        self.assertEqual(original, hashlib.sha256(source.read_bytes()).digest())
        fat = install.Fat(dest)
        games = install.directory(fat, 0, "GAMES")
        indy = install.directory(fat, games, "INDY")
        self.assertIsNotNone(fat.find(indy, install.short_name("INDY.EXE")))
        self.assertIsNotNone(install.directory(fat, indy, "DATA"))
        self.assertIn(b"INDY.EXE /E\r\n", dest.read_bytes())
        with self.assertRaises(ValueError):
            install.install(source, dest, self.extra)
        assets = self.root / "assets.json"
        assets.write_text(json.dumps({"profile": "pc5150-games-ega", "bios": "bios.rom",
                                      "hardDisk": "new.img"}), encoding="utf-8")
        output = self.root / "scenarios"
        extra_scenarios.generate(self.extra, assets, output, 1000)
        scenario = json.loads((output / "INDY.json").read_text(encoding="utf-8"))
        self.assertEqual(str(dest.resolve()), scenario["hardDisk"])
        self.assertEqual("C:\\GAMES\\INDY.BAT\r", scenario["steps"][0]["text"])
        self.assertEqual("TEST OK", scenario["expectedText"])
        with self.assertRaises(ValueError):
            extra_scenarios.generate(self.extra, assets, output, 1000)

    def test_invalid_entries_do_not_create_output(self):
        source, dest = self.root / "source.img", self.root / "new.img"
        make_image(source)
        for game in (
            {"id": "POP", "executable": "INDY.EXE"},
            {"id": "INDY", "executable": "MISSING.EXE"},
            {"id": "INDY", "executable": "INDY.EXE", "arguments": ["&DEL"]},
            {"id": "../BAD", "executable": "INDY.EXE"},
        ):
            with self.subTest(game=game):
                self.manifest.write_text(json.dumps([game]), encoding="utf-8")
                with self.assertRaises(ValueError):
                    install.install(source, dest, self.extra)
                self.assertFalse(dest.exists())

    def test_invalid_dos_filename_and_duplicate_id(self):
        (self.extra / "INDY" / "TOOLONGNAME.DAT").write_bytes(b"x")
        with self.assertRaises(ValueError):
            install.load_extra(self.extra)
        (self.extra / "INDY" / "TOOLONGNAME.DAT").unlink()
        games = json.loads(self.manifest.read_text(encoding="utf-8"))
        self.manifest.write_text(json.dumps(games * 2), encoding="utf-8")
        with self.assertRaises(ValueError):
            install.load_extra(self.extra)


if __name__ == "__main__":
    unittest.main()
