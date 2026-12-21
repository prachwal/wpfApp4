"""Nominal timing and normalized edge analysis tests; no hardware captures."""

from fractions import Fraction
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from material_manifest import init_workspace, verify_artifact
from mtx_fdx_timing import analyze, csv_bytes, period_cycles, read_csv, scenarios, simulate


class FdxTimingTests(unittest.TestCase):
    def test_exact_period_and_boundaries(self):
        p = period_cycles(4_000_000, 300)
        self.assertEqual(p, 800_000)
        cases = scenarios(p, 0)
        for name, out, delay in (("before", p-1, 1), ("on", p, p), ("after", p+1, p-1)):
            with self.subTest(name=name):
                rows = simulate(cases[name], p)
                changes = [(t, level) for t, signal, level in rows if signal == "RY5"]
                self.assertEqual(changes, [(0, 0), (out, 1), (out+delay, 0)])
                self.assertEqual([t for t, s, v in rows if s == "INDEX" and v == 1],
                                 [i*p for i in range(6)])
        self.assertEqual(period_cycles(4_000_000, 360), Fraction(2_000_000, 3))
        with self.assertRaises(ValueError):
            period_cycles(0, 300)
        with self.assertRaises(ValueError):
            scenarios(p, p)

    def test_fractional_revolutions_do_not_accumulate_rounding(self):
        p = period_cycles(4_000_000, 360)
        rows = simulate([], p, phase=1)
        indexes = [t for t, s, v in rows if s == "INDEX" and v == 1]
        self.assertEqual(indexes, [n*p-1 for n in range(1, 6)])
        parsed = read_csv(csv_bytes({"trial": rows}, 4_000_000))["trial"]
        ns = [t for t, s, v in parsed if s == "INDEX" and v == 1]
        self.assertEqual(ns[2] - ns[0], 333_333_333)

    def test_reset_media_selection_and_independent_eight_inch(self):
        p = Fraction(800_000)
        cases = scenarios(p, 0)
        trials = {name: simulate(events, p) for name, events in cases.items()}
        self.assertFalse(any(s == "INDEX" for t, s, v in trials["no_index"] if t > 0))
        eight = [(t, s, v) for t, s, v in trials["eight"] if s in ("RY5", "RY8")]
        self.assertEqual(eight[:4], [(0, "RY5", 0), (0, "RY8", 1),
                                     (p/4, "RY5", 1), (p/4, "RY8", 0)])
        self.assertEqual(len(eight), 4)
        reset = [(t, v) for t, s, v in trials["reset"] if s == "RY5"]
        self.assertEqual(reset, [(0, 0), (p/4, 1), (p/2+1, 0)])
        media = [(t, v) for t, s, v in trials["media"] if s == "RY5"]
        self.assertEqual(media, [(0, 0), (p/4, 1), (p*5/2, 0)])
        report = analyze(read_csv(csv_bytes(trials, 4_000_000)))
        self.assertIn("superseded", report["errors"])
        self.assertIn("interrupted:RESET", report["errors"])
        self.assertIn("interrupted:EJECT", report["errors"])
        self.assertIn("missing_index", report["errors"])
        self.assertTrue(all(not e["errors"] for e in report["episodes"] if e["trial"] == "eight"))

    def test_analyzer_separates_trials_and_rejects_bad_edges(self):
        data = (b"trial,signal,t_ns,level\n"
                b"a,SELECT5,0,1\na,OUT45,10,1\na,RY5,11,1\na,RY5,12,0\na,INDEX,20,1\n"
                b"b,SELECT5,0,1\nb,OUT45,10,1\nb,INDEX,30,1\nb,RY5,35,0\n"
                b"c,SELECT8,0,1\nc,OUT45,1,1\nc,INDEX,5,1\nc,RY8,6,0\n")
        # A first observed level is a baseline, so supply RY5 high before its falling edge.
        data = data.replace(b"b,OUT45", b"b,RY5,0,1\nb,OUT45").replace(b"c,OUT45", b"c,RY8,0,1\nc,OUT45")
        result = analyze(read_csv(data), 2)
        self.assertEqual(result["errors"], {"ry5_before_index": 1})
        self.assertEqual(result["delays"]["out_to_index_ns"], {"n": 2, "min": 4, "median": 12, "max": 20})
        self.assertEqual(result["episodes"][1]["index_to_ry5_ns"], 5)
        missing = analyze(read_csv(b"trial,signal,t_ns,level\na,INDEX,0,1\n"))
        self.assertEqual(missing["errors"], {"missing_out45": 1})
        for bad in (b"bad,header\n", b"trial,signal,t_ns,level\na,INDEX,-1,1\n",
                    b"trial,signal,t_ns,level\na,INDEX,2,1\na,INDEX,1,0\n",
                    b"trial,signal,t_ns,level\na,INDEX,1,2\n"):
            with self.subTest(bad=bad), self.assertRaises(ValueError):
                read_csv(bad)
        with self.assertRaises(ValueError):
            analyze({}, 0)

    def test_cli_manifests_and_determinism(self):
        with tempfile.TemporaryDirectory() as directory:
            root = init_workspace(Path(directory) / "materials")
            cli = Path(__file__).with_name("fdx-ready-timing.py")
            for name in ("first", "second"):
                subprocess.run([sys.executable, str(cli), "generate", str(root), name],
                               check=True, capture_output=True)
            self.assertEqual((root / "synthetic/first.csv").read_bytes(),
                             (root / "synthetic/second.csv").read_bytes())
            subprocess.run([sys.executable, str(cli), "analyze", str(root / "synthetic/first.csv"),
                            str(root), "report", "--kind", "synthetic_fixture", "--resolution-ns", "250"],
                           check=True, capture_output=True)
            manifest = verify_artifact(root / "synthetic/report.json.json")
            self.assertEqual(manifest["kind"], "synthetic_fixture")
            report = json.loads((root / "synthetic/report.json").read_bytes())
            self.assertEqual(report["resolution_ns"], 250)


if __name__ == "__main__":
    unittest.main()
