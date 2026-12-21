"""Tests for local material provenance and safe copies."""

import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

import material_manifest as materials

CLI = Path(__file__).with_name("material-manifest.py")


class MaterialManifestTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.workspace = materials.init_workspace(self.root / "work")
        self.source = self.root / "source.bin"
        self.source.write_bytes(b"abc")
        self.hashes = materials.fingerprint(b"abc")

    def copy(self, workspace=None, **changes):
        expected = {key: self.hashes[key] for key in ("size", "crc32", "sha1")}
        expected.update(changes)
        return materials.verified_copy(self.source, workspace or self.workspace, "sample.bin",
                                       kind="original_dump", device="test", **expected)

    def test_deterministic_copy_and_verification(self):
        first = self.copy()
        second = self.copy(materials.init_workspace(self.root / "other"))
        self.assertEqual(first.read_bytes(), second.read_bytes())
        manifest = materials.verify_artifact(first)
        self.assertEqual(manifest["source_sha256"], self.hashes["sha256"])
        self.assertEqual(manifest["output_sha256"], self.hashes["sha256"])
        self.assertEqual((first.parent / "sample.bin").read_bytes(), b"abc")

    def test_bad_input_and_existing_files_are_preserved(self):
        with self.assertRaises(ValueError):
            self.copy(crc32="00000000")
        self.assertEqual(list((self.workspace / "original").iterdir()), [])
        sidecar = self.copy()
        original = sidecar.read_bytes()
        with self.assertRaises(FileExistsError):
            self.copy()
        self.assertEqual(sidecar.read_bytes(), original)
        self.assertEqual(self.source.read_bytes(), b"abc")

    def test_existing_sidecar_removes_only_new_artifact(self):
        sidecar = self.workspace / "original" / "sample.bin.json"
        sidecar.write_bytes(b"keep")
        with self.assertRaises(FileExistsError):
            self.copy()
        self.assertEqual(sidecar.read_bytes(), b"keep")
        self.assertFalse((sidecar.parent / "sample.bin").exists())

    def test_traversal_and_repository_workspace_rejected(self):
        with self.assertRaises(ValueError):
            materials.init_workspace(materials.ROOT / "work")
        for name in ("../escape", "..\\escape", "C:escape", ".", ""):
            with self.subTest(name=name), self.assertRaises(ValueError):
                materials.write_artifact(self.workspace, name, b"x", kind="synthetic_fixture", device="test")

    def test_corruption_and_invalid_manifest_rejected(self):
        sidecar = self.copy()
        (sidecar.parent / "sample.bin").write_bytes(b"abd")
        with self.assertRaises(ValueError):
            materials.verify_artifact(sidecar)
        manifest = json.loads(sidecar.read_text(encoding="utf-8"))
        manifest["output_file"] = "../sample.bin"
        sidecar.write_text(json.dumps(manifest), encoding="utf-8")
        with self.assertRaises(ValueError):
            materials.verify_artifact(sidecar)

    def test_cli_help_and_errors(self):
        help_result = subprocess.run([sys.executable, CLI, "--help"], capture_output=True, text=True)
        self.assertEqual(help_result.returncode, 0)
        self.assertIn("verify", help_result.stdout)
        bad = subprocess.run([sys.executable, CLI, "verify", self.root / "missing.json"], capture_output=True)
        self.assertNotEqual(bad.returncode, 0)

    def test_cli_copy_and_verify(self):
        command = [sys.executable, CLI, "copy", self.workspace, self.source, "sample.bin",
                   "--kind", "original_dump", "--device", "test", "--size", "3",
                   "--crc32", self.hashes["crc32"], "--sha1", self.hashes["sha1"]]
        subprocess.run(command, check=True, capture_output=True)
        sidecar = self.workspace / "original" / "sample.bin.json"
        subprocess.run([sys.executable, CLI, "verify", sidecar], check=True, capture_output=True)
        self.assertNotEqual(subprocess.run(command, capture_output=True).returncode, 0)


if __name__ == "__main__":
    unittest.main()
