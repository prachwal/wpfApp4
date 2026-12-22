"""CLI regression tests; set WPFAPP4_PROFILE_ASSETS for the slow DOS run."""

import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
PROJECT = ROOT / 'tools/profile-verify/profile-verify.csproj'
DLL = PROJECT.parent / 'bin/Release/net10.0/profile-verify.dll'


class ProfileVerificationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(['dotnet', 'build', str(PROJECT), '-c', 'Release', '--no-restore', '-p:BuildProjectReferences=false',
                        '-m:1', '-nr:false', '--nologo', '-v', 'quiet'],
                       cwd=ROOT, check=True, capture_output=True, text=True)

    def run_cli(self, *args):
        return subprocess.run(['dotnet', str(DLL), *args], cwd=ROOT, capture_output=True, text=True)

    def test_all_l0_and_reports(self):
        with tempfile.TemporaryDirectory() as output:
            run = self.run_cli('verify', '--all', '--timing', 'exact', '--output', output)
            self.assertEqual(0, run.returncode, run.stderr)
            reports = json.loads(run.stdout)
            self.assertEqual(['ibm-pc-5160', 'ibm-ps2-30', 'ibm-pc-5170'], [r['Id'] for r in reports])
            for report in reports:
                self.assertEqual(('pass', 'skipped', 'exact'), (report['L0'], report['L2'], report['Timing']))
                self.assertRegex(report['ConfigurationSha256'], r'^[0-9A-F]{64}$')
                self.assertEqual(report, json.loads((Path(output) / (report['Id'] + '.json')).read_text()))
                self.assertTrue((Path(output) / (report['Id'] + '.md')).is_file())

    def test_invalid_arguments_and_missing_assets(self):
        self.assertEqual(0, self.run_cli('--help').returncode)
        self.assertEqual(2, self.run_cli('verify', '--profile', 'unknown').returncode)
        self.assertEqual(2, self.run_cli('verify', '--all', '--timing', 'unknown').returncode)
        self.assertEqual(2, self.run_cli('verify', '--all', '--assets').returncode)
        with tempfile.TemporaryDirectory() as directory:
            assets = Path(directory) / 'assets.json'
            assets.write_text('{"ibm-pc-5170":{"bios":"missing.rom","floppy":"missing.img"}}')
            run = self.run_cli('verify', '--profile', 'ibm-pc-5170', '--assets', str(assets))
            self.assertEqual(1, run.returncode)
            self.assertEqual('fail', json.loads(run.stdout)[0]['L2'])

    def test_landmark_requires_numeric_score_pattern(self):
        with tempfile.TemporaryDirectory() as directory:
            assets = Path(directory) / 'assets.json'
            assets.write_text(json.dumps({'ibm-pc-5170': {'bios': 'missing.rom', 'floppy': 'missing.img',
                                                         'landmarkCommand': 'SPEEDCOM', 'landmarkResult': 'SPEEDCOM'}}))
            run = self.run_cli('verify', '--profile', 'ibm-pc-5170', '--assets', str(assets))
            self.assertEqual(1, run.returncode)
            self.assertIn('score group', json.loads(run.stdout)[0]['Detail'])

    def test_landmark_command_rejects_shell_syntax(self):
        with tempfile.TemporaryDirectory() as directory:
            assets = Path(directory) / 'assets.json'
            for command in ('SPEEDCOM & DIR', 'SPEEDCOM /B >OUT', 'SPEEDCOM\rDIR', 'SPEEDCOM /Q|DIR', 'SPEEDCOM\n'):
                with self.subTest(command=command):
                    assets.write_text(json.dumps({'ibm-pc-5170': {
                        'bios': 'missing.rom', 'floppy': 'missing.img',
                        'landmarkCommand': command, 'landmarkResult': r'Clock: (?<score>[0-9.]+)'}}))
                    run = self.run_cli('verify', '--profile', 'ibm-pc-5170', '--assets', str(assets))
                    self.assertEqual(1, run.returncode)
                    self.assertIn('slash switches', json.loads(run.stdout)[0]['Detail'])

    @unittest.skipUnless(os.environ.get('WPFAPP4_PROFILE_ASSETS'), 'Local DOS assets required for Slow test')
    def test_slow_dos_benchmarks(self):
        run = self.run_cli('verify', '--all', '--assets', os.environ['WPFAPP4_PROFILE_ASSETS'])
        self.assertEqual(0, run.returncode, run.stdout + run.stderr)
        for report in json.loads(run.stdout):
            self.assertEqual('pass', report['L2'])
            self.assertEqual(['Dhrystone', 'Landmark'], [b['Name'] for b in report['Benchmarks']])
            self.assertGreater(report['Benchmarks'][0]['BenchmarkSeconds'], 0)
            self.assertTrue(all(b['ObservationCycles'] > 0 for b in report['Benchmarks']))


if __name__ == '__main__':
    unittest.main()
