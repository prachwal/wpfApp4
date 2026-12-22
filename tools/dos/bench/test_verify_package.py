import hashlib
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

import verify_package as package

sys.path.insert(0, str(package.HERE.parent / "games"))
from test_install import make_image  # noqa: E402
from hdd_add_tree import Fat  # noqa: E402
from install import short_name  # noqa: E402


class PackageTests(unittest.TestCase):
    def test_inventory_and_read_only_cli(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            image = root / "synthetic.img"
            make_image(image)
            fat = Fat(image)
            tools = fat.mkdir(0, short_name("TOOLS"))
            fat.put_file(tools, short_name("TOPBENCH.EXE"), b"synthetic fixture")
            fat.save()
            before = image.read_bytes()
            found = package.inventory(image)
            self.assertEqual(hashlib.sha256(b"synthetic fixture").hexdigest(), found["TOPBENCH"]["sha256"])
            self.assertIsNone(found["JOYCHECK"])
            assets = root / "assets.json"
            assets.write_text(json.dumps({"hardDisk": str(image)}), encoding="utf-8")
            run = subprocess.run([sys.executable, str(package.HERE / "verify_package.py"),
                                  "--assets", str(assets), "--output", str(root / "out"), "--inventory-only"],
                                 capture_output=True, text=True)
            self.assertEqual(run.returncode, 1)
            self.assertEqual(json.loads((root / "out/summary.json").read_text())["programs"]["TOPBENCH"]["status"], "not-run")
            self.assertEqual(before, image.read_bytes())

    def test_scenarios_and_score(self):
        spec = package.scenario({"profile": "test"}, "TOPBENCH", "TOPBENCH.EXE", 10, 20)
        self.assertEqual(spec["steps"][0]["text"], "C:" + chr(92) + "TOOLS" + chr(92) + "TOPBENCH.EXE /i")
        self.assertEqual(spec["steps"][1], {"cycles": 1_000_000})
        self.assertEqual(spec["steps"][2], {"text": chr(13)})
        self.assertEqual(spec["steps"][3]["waitFor"], "3DGame opcode exercise:")
        self.assertEqual(package.top_score({"ScreenText": "Score: 123"}), 123)
        self.assertIsNone(package.top_score({"ScreenText": "Score: 0"}))
        self.assertEqual(package.top_metrics({"ScreenText": "Memory: 42 ?s"}), {"memory": 42})
        self.assertEqual(package.top_metrics({"ScreenText": "Memory: 4"}), {})
        other = package.scenario({}, "JOYCHECK", "JOYCHECK.EXE", 10, 20)
        self.assertEqual(other["steps"][3], {"cycles": 10})


if __name__ == "__main__":
    unittest.main()
