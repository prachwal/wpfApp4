"""Headless runner integration tests using a synthetic halt-only BIOS."""
import json
import subprocess
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
DLL = HERE / "bin" / "Release" / "net10.0" / "profile-verify.dll"


class GameRunnerTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", str(HERE / "profile-verify.csproj"), "-c", "Release",
                        "--no-restore", "-p:BuildProjectReferences=false", "--nologo", "-v", "quiet", "-m:1", "-nr:false"],
                       check=True, capture_output=True, text=True)

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        (self.root / "bios.bin").write_bytes(bytes([0xF4]) * 8192)
        self.scenario = {
            "id": "synthetic-halt", "profile": "ibm-pc-5160", "timing": "fast",
            "bios": "bios.bin", "bootCycles": 1000000, "requireNonBlank": False,
            "steps": [{"cycles": 1000000}, {"capture": "checkpoint"}]
        }

    def cli(self, *args):
        return subprocess.run(["dotnet", str(DLL), "game", *map(str, args)],
                              text=True, capture_output=True, timeout=60)

    def run_scenario(self, name, *args):
        path = self.root / "scenario.json"
        path.write_text(json.dumps(self.scenario), encoding="utf-8")
        return self.cli("--scenario", path, "--output", self.root / name, *args)

    def test_repeat_and_compare(self):
        self.scenario["steps"] = [{"key": "RIGHT", "down": True}, {"cycles": 1000000},
                                  {"key": "RIGHT", "down": False}, {"capture": "checkpoint"}]
        first = self.run_scenario("first")
        self.assertEqual(first.returncode, 0, first.stderr)
        report = self.root / "first" / "report.json"
        data = json.loads(report.read_text())
        self.assertEqual([c["Name"] for c in data["Captures"]], ["checkpoint", "final"])
        self.assertGreater(data["SampleCount"], 0)
        self.assertTrue((report.parent / "final.ppm").read_bytes().startswith(b"P6\n"))
        second = self.run_scenario("second", "--baseline", report)
        self.assertEqual(second.returncode, 0, second.stderr)
        self.assertTrue(json.loads((self.root / "second" / "report.json").read_text())["BaselineMatch"])
        data["Rms"] += 1
        bad = self.root / "bad.json"
        bad.write_text(json.dumps(data))
        self.assertEqual(self.cli("compare", "--actual", report, "--baseline", bad).returncode, 1)
        data["Inputs"] = None
        bad.write_text(json.dumps(data))
        self.assertEqual(self.cli("compare", "--actual", report, "--baseline", bad).returncode, 1)

    def test_invalid_steps_and_existing_output(self):
        for step in ({"capture": "../escape"}, {"key": "UNKNOWN", "down": True},
                     {"cycles": 0}, {"text": "a", "cycles": 1}, {"key": "A"}):
            with self.subTest(step=step):
                self.scenario["steps"] = [step]
                self.assertEqual(self.run_scenario("invalid").returncode, 2)
        self.scenario["steps"] = []
        self.assertEqual(self.run_scenario("first").returncode, 0)
        self.assertEqual(self.run_scenario("first").returncode, 2)

    def test_expectation_and_boot_timeout(self):
        self.scenario["requireNonBlank"] = True
        self.assertEqual(self.run_scenario("blank").returncode, 1)
        self.scenario["requireNonBlank"] = False
        self.scenario["bootPrompt"] = "C:>"
        self.assertEqual(self.run_scenario("timeout").returncode, 1)
        report = json.loads((self.root / "timeout" / "report.json").read_text())
        self.assertIn("Boot prompt timed out", report["Detail"])

    def test_speaker_pcm(self):
        bios = bytearray([0x90] * 65536)
        # Reset far jump to F000:0000, program PIT channel 2, enable speaker, loop.
        bios[0xFFF0:0xFFF5] = bytes.fromhex("EA 00 00 00 F0")
        code = bytes.fromhex("B0 B6 E6 43 B0 A9 E6 42 B0 04 E6 42 B0 03 E6 61 EB FE")
        bios[:len(code)] = code
        (self.root / "bios.bin").write_bytes(bios)
        self.scenario["minimumRms"] = 1
        self.scenario["steps"] = [{"cycles": 3000000}]
        result = self.run_scenario("speaker")
        self.assertEqual(result.returncode, 0, result.stderr)
        report = json.loads((self.root / "speaker" / "report.json").read_text())
        self.assertGreater(report["Rms"], 1)
        self.assertGreater(report["SampleCount"], 1000)

    def test_help(self):
        self.assertEqual(self.cli("--help").returncode, 0)
        self.assertEqual(self.cli("--unknown", "x").returncode, 2)


if __name__ == "__main__":
    unittest.main()
