"""Tests for evidence-labelled netlists and independent 8255 vectors."""

from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from pi5_mode2_vectors import CHIP_SIGNALS, vectors, wire_level
from pi5_netlist import dot, report


def row(net, pin, confidence):
    return {"net": net, "pin": pin, "source": "synthetic test", "confidence": confidence}


class Pi5DiagnosticsTests(unittest.TestCase):
    def test_netlist_evidence_and_conflicts(self):
        result = report([row("N1", "8255.PA0", "confirmed"), row("N2", "8255.PA0", "confirmed"),
                         row("N3", "8255.PA1", "inferred"), row("", "8255.PA2", "unknown")])
        self.assertEqual(result["conflicts"], {"8255.PA0": ["N1", "N2"]})
        self.assertIn("8255.PA1", result["unconfirmed_8255"])
        self.assertEqual(len(result["unconfirmed"]), 2)
        self.assertIn("style=dashed", dot(result))
        with self.assertRaises(ValueError):
            report([row("", "8255.PA0", "confirmed")])
        with self.assertRaises(ValueError):
            report([row("N1", "8255.PA0", "guessed")])
        with self.assertRaises(ValueError):
            report([row("N1", "8255.PA0", "confirmed")] * 2)

    def test_mode2_datasheet_status(self):
        cases = {case["name"]: case["steps"] for case in vectors()}
        host = cases["host_to_device"]
        self.assertEqual([step["pc"] for step in host[:5]], [0xd0, 0xd0, 0x50, 0x90, 0xd8])
        device = cases["device_to_host"]
        self.assertEqual([step["pc"] for step in device], [0xd0, 0xd0, 0xd0, 0xe0, 0xf8, 0xd0])
        self.assertEqual(device[-1]["read"], 0x42)
        self.assertEqual(wire_level("stb", True, CHIP_SIGNALS), {"port": "C", "bit": 4, "level": 0})

    def test_wiring_polarity_is_explicit(self):
        mapping = {"stb": {"port": "C", "bit": 2, "active_low": False}}
        self.assertEqual(wire_level("stb", True, mapping)["level"], 1)
        mapping["stb"]["bit"] = 8
        with self.assertRaises(ValueError):
            wire_level("stb", True, mapping)
        for invalid in (None, {}, {"stb": {}}, {"stb": {"port": "C", "bit": True, "active_low": False}}):
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                wire_level("stb", True, invalid)

    def test_cli_wiring_errors_and_determinism(self):
        cli = Path(__file__).with_name("pi5_mode2_vectors.py")
        first = subprocess.run([sys.executable, cli], check=True, capture_output=True)
        second = subprocess.run([sys.executable, cli], check=True, capture_output=True)
        self.assertEqual(first.stdout, second.stdout)
        with tempfile.TemporaryDirectory() as directory:
            wiring = Path(directory) / "wiring.json"
            for content in ("{", "{}", "null"):
                wiring.write_text(content, encoding="utf-8")
                result = subprocess.run([sys.executable, cli, "--wiring", wiring], capture_output=True, text=True)
                self.assertNotEqual(result.returncode, 0)
                self.assertNotIn("Traceback", result.stderr)


if __name__ == "__main__":
    unittest.main()
