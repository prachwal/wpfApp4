from pathlib import Path
import tempfile
import unittest

from build_cmdcycles import prepare


class BuildCmdcyclesTests(unittest.TestCase):
    def test_prepare_changes_only_the_copy(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source = root / "upstream"
            (source / "src").mkdir(parents=True)
            main = source / "src/main.c"
            original = b"#define SCREEN_MODE         8 // screen\r\n"
            main.write_bytes(original)
            target = root / "build"
            target.mkdir()
            prepare(source, target, 6)
            self.assertEqual(original, main.read_bytes())
            self.assertEqual(b"#define SCREEN_MODE         6 // screen\r\n", (target / "src/main.c").read_bytes())
            self.assertTrue((target / "out").is_dir())

    def test_rejects_unexpected_upstream_definition(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source = root / "upstream"
            (source / "src").mkdir(parents=True)
            (source / "src/main.c").write_bytes(b"#define SCREEN_MODE 9\n")
            with self.assertRaises(ValueError):
                prepare(source, root / "build", 5)


if __name__ == "__main__":
    unittest.main()
