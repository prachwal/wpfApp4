import copy
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from compare_references import CATALOG, compare, read_json, verdict


class ReferenceTests(unittest.TestCase):
    def setUp(self):
        self.catalog = read_json(CATALOG)
        self.local = [{
            "Id": "ibm-pc-5160", "Board": "ibm-pc-5160", "Cpu": "8088",
            "BusBits": 8, "ClockHz": 4772727, "RamKb": 640, "Timing": "fast",
            "L2": "pass", "Inputs": {"biosSha256": "a", "videoSha256": "b", "floppySha256": "c"},
            "Benchmarks": [{"Name": "Dhrystone", "Score": 100}]
        }]
        self.oracle = {"oracle": "synthetic fixture", "version": "1", "reports": copy.deepcopy(self.local)}

    def test_catalog_sources_and_calculations(self):
        self.assertEqual(1, self.catalog["schemaVersion"])
        runs = {"ibm-pc-5160": 10352, "ibm-ps2-30": 19912, "ibm-pc-5170": 36408}
        for profile, entries in self.catalog["profiles"].items():
            for entry in entries:
                self.assertIn(entry["source"], self.catalog["sources"])
                self.assertTrue(entry["confidence"])
                if entry["confidence"] == "calculated":
                    self.assertAlmostEqual(runs[profile] * 18.2065 / 364, entry["value"], delta=0.05)

    def test_range_verdicts(self):
        self.assertEqual("pass", verdict(100, 99, 101, 0.05))
        self.assertEqual("inconclusive", verdict(100, 80, 120, 0.05))
        self.assertEqual("fail", verdict(130, 80, 120, 0.05))
        self.assertEqual("pass", verdict(95, 100, 100, 0.05))
        for args in ((1, 2, 1, 0.05), (0, 1, 1, 0.05), (1, 1, 1, -1), (float("nan"), 1, 1, 0.05)):
            with self.assertRaises(ValueError):
                verdict(*args)

    def test_differential_requires_matching_inputs_and_configuration(self):
        self.assertEqual("pass", compare(self.local, self.oracle, self.catalog, 0.05)["results"][0]["verdict"])
        self.oracle["reports"][0]["Inputs"]["floppySha256"] = "different"
        self.assertEqual("inconclusive", compare(self.local, self.oracle, self.catalog, 0.05)["results"][0]["verdict"])
        self.oracle["reports"] = copy.deepcopy(self.local)
        self.oracle["reports"][0]["Timing"] = "exact"
        self.assertEqual("inconclusive", compare(self.local, self.oracle, self.catalog, 0.05)["results"][0]["verdict"])

    def test_differential_score_and_range(self):
        bench = self.oracle["reports"][0]["Benchmarks"][0]
        bench["Score"] = 200
        self.assertEqual("fail", compare(self.local, self.oracle, self.catalog, 0.05)["results"][0]["verdict"])
        bench["Range"] = [70, 130]
        self.assertEqual("inconclusive", compare(self.local, self.oracle, self.catalog, 0.05)["results"][0]["verdict"])

    def test_external_command_and_cli_errors(self):
        script = Path(__file__).with_name("compare_references.py")
        with tempfile.TemporaryDirectory() as directory:
            local = Path(directory) / "local.json"
            oracle = Path(directory) / "oracle.json"
            local.write_text(json.dumps(self.local), encoding="utf-8")
            oracle.write_text(json.dumps(self.oracle), encoding="utf-8")
            command = [sys.executable, str(script), "--report", str(local)]
            run = subprocess.run(command + ["--oracle-command", sys.executable, "-c",
                                 "import pathlib,sys; print(pathlib.Path(sys.argv[1]).read_text())", str(oracle)],
                                 capture_output=True, text=True)
            self.assertEqual(0, run.returncode, run.stderr)
            self.assertEqual("pass", json.loads(run.stdout)["results"][0]["verdict"])
            oracle.write_text("invalid", encoding="utf-8")
            run = subprocess.run(command + ["--oracle-report", str(oracle)], capture_output=True, text=True)
            self.assertEqual(2, run.returncode)


if __name__ == "__main__":
    unittest.main()
