import copy
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

from compare_baselines import BASELINE, PROFILES, compare

ROOT = Path(__file__).resolve().parents[2]
DLL = ROOT / "tools/profile-verify/bin/Release/net10.0/profile-verify.dll"


def read_report(directory, profile):
    return json.loads((directory / f"{profile}.json").read_text(encoding="utf-8-sig"))


class BaselineTests(unittest.TestCase):
    def test_checked_in_reports_match_recorded_levels(self):
        for profile in PROFILES:
            with self.subTest(profile=profile):
                report = read_report(BASELINE, profile)
                self.assertEqual(profile, report["Id"])
                self.assertEqual([], compare(report, report))

    def test_comparison_rejects_changed_inputs_and_incomplete_results(self):
        baseline = read_report(BASELINE, PROFILES[0])
        for key in ("Timing", "ConfigurationSha256", "Inputs", "L2"):
            actual = copy.deepcopy(baseline)
            actual[key] = "changed"
            with self.subTest(key=key), self.assertRaises(ValueError):
                compare(actual, baseline)
        actual = copy.deepcopy(baseline)
        actual["Benchmarks"][0]["Score"] *= 1.1
        self.assertTrue(compare(actual, baseline))

    @unittest.skipUnless(os.environ.get("WPFAPP4_PROFILE_ASSETS"), "Local DOS assets required for Slow baseline")
    def test_slow_matches_baseline(self):
        with tempfile.TemporaryDirectory() as output:
            for profile in PROFILES:
                with self.subTest(profile=profile):
                    baseline = read_report(BASELINE, profile)
                    command = ["dotnet", str(DLL), "verify", "--profile", profile, "--timing", "fast", "--output", output]
                    if baseline["L2"] != "skipped":
                        command += ["--assets", os.environ["WPFAPP4_PROFILE_ASSETS"]]
                    run = subprocess.run(command, cwd=ROOT, capture_output=True, text=True)
                    self.assertEqual(0, run.returncode, run.stdout + run.stderr)
                    self.assertEqual([], compare(read_report(Path(output), profile), baseline))


if __name__ == "__main__":
    unittest.main()
