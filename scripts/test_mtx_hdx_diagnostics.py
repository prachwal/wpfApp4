"""Synthetic archive, CP/M and SASI diagnostic tests."""

import io
from pathlib import Path
import stat
import struct
import subprocess
import sys
import tempfile
import unittest
import zipfile

from material_manifest import init_workspace, verify_artifact
from mtx_hdx_cpm import BOOT, DISKDEFS, LOGICAL_TRACK, cpm_files, imd_raw
from mtx_hdx_diagnostics import (archive_members, bios_jumps, cdb6, decode_dpb, decode_dph,
                                 fixture_image, flow, intel_hex, io_candidates)
from mtx_hdx_vectors import local_vectors


def hex_record(address, kind, data=b""):
    record = bytes([len(data)]) + address.to_bytes(2, "big") + bytes([kind]) + data
    return b":" + (record + bytes([-sum(record) & 255])).hex().upper().encode() + b"\r\n"


def test_disk():
    raw = bytearray(b"\xe5" * (40 * 2 * 16 * 256))
    entry = bytearray(32)
    entry[1:12] = b"HELLO   COM"
    entry[15], entry[16] = 2, 1
    raw[BOOT:BOOT+32] = entry
    raw[BOOT+2048:BOOT+2048+256] = bytes(range(256))
    imd = bytearray(b"IMD synthetic\x1a")
    for c in range(40):
        for h in range(2):
            imd.extend(bytes([3, c, h, 16, 1]) + bytes(range(1, 17)))
            for r in range(16):
                offset = ((c * 2 + h) * 16 + r) * 256
                imd.extend(b"\x01" + raw[offset:offset+256])
    return bytes(raw), bytes(imd)


class HdxDiagnosticsTests(unittest.TestCase):
    def test_archive_rejects_traversal_duplicates_and_symlinks(self):
        for names in (("../bad",), ("C:\\bad",), ("/bad",), ("A", "a"), ("a/../b",)):
            buf = io.BytesIO()
            with zipfile.ZipFile(buf, "w") as archive:
                for name in names:
                    archive.writestr(name, b"x")
            buf.seek(0)
            with self.subTest(names=names), self.assertRaises(ValueError):
                archive_members(buf)
        buf = io.BytesIO()
        with zipfile.ZipFile(buf, "w") as archive:
            info = zipfile.ZipInfo("link")
            info.create_system = 3
            info.external_attr = (stat.S_IFLNK | 0o777) << 16
            archive.writestr(info, "target")
        buf.seek(0)
        with self.assertRaises(ValueError):
            archive_members(buf)

    def test_hex_jump_dph_and_dpb_validation(self):
        jumps = b"".join(b"\xc3\x00\xd1" for _ in range(17))
        data = hex_record(0xd100, 0, jumps) + hex_record(0, 1)
        memory = intel_hex(data)
        self.assertEqual(bios_jumps(memory)[0]["address"], 0xd100)
        self.assertEqual(bios_jumps(memory)[0]["entries"][9]["role"], "seldsk")
        self.assertEqual(decode_dph(dict(enumerate(bytes(16), 0x200)), 0x200)["DPB"], 0)
        self.assertEqual(intel_hex(hex_record(0x100, 0, b"x") + b":0000000000\r\n\x1a")[(0x100)], ord("x"))
        for bad in (data[:-4], data.replace(b"C3", b"C2", 1), data + hex_record(0x100, 0, b"x"),
                    hex_record(0x100, 0, b"x") * 2 + hex_record(0, 1)):
            with self.subTest(bad=bad[:20]), self.assertRaises(ValueError):
                intel_hex(bad)
        dpb = struct.pack("<HBBBHHBBHH", 26, 4, 15, 1, 155, 63, 0x80, 0, 16, 2)
        self.assertFalse(decode_dpb(dpb, 98)["errors"])
        self.assertEqual(decode_dpb(dpb)["physical_block_bytes"], "unknown")
        self.assertTrue(decode_dpb(dpb, 97)["errors"])
        bad = bytearray(dpb)
        bad[3] = 0
        self.assertTrue(decode_dpb(bad)["errors"])

    def test_cpm_image_and_invalid_sectors(self):
        raw, imd = test_disk()
        self.assertEqual(imd_raw(imd, "memotech-type03"), raw)
        boot, files = cpm_files(raw, "memotech-type03")
        self.assertEqual(len(boot), BOOT)
        self.assertEqual(files["u00-HELLO.COM"], bytes(range(256)))
        self.assertEqual(DISKDEFS["memotech-type07"]["tracks"], 196)
        with self.assertRaises(ValueError):
            imd_raw(imd[:-1], "memotech-type03")
        broken = bytearray(raw)
        broken[BOOT+16] = 0
        with self.assertRaises(ValueError):
            cpm_files(broken, "memotech-type03")
        with self.assertRaises(ValueError):
            cpm_files(raw, "memotech-type07")

    def test_flow_and_sasi_vectors(self):
        code = bytes.fromhex("c30601 d320 00 db24 c9")
        decoded = [{"length": 1, "mnemonic": "test"} for _ in code]
        decoded[0] = {"length": 3, "mnemonic": "JP"}
        decoded[3] = decoded[6] = {"length": 2, "mnemonic": "IO"}
        trace = flow(code, 0x100, [0x100], decoded)
        self.assertEqual([x["port"] for x in trace["io"]], [0x24])
        self.assertEqual(len(io_candidates(code)), 2)
        self.assertEqual(cdb6(8, 0x1234, 1).hex(), "080012340100")
        self.assertEqual(cdb6(10, 0, 256, 7).hex(), "0ae000000000")
        for args in ((1, 0, 1), (8, 2**21, 1), (8, 0, 0), (8, 0, 1, 8)):
            with self.subTest(args=args), self.assertRaises(ValueError):
                cdb6(*args)
        self.assertEqual(len(local_vectors()), 13)
        self.assertNotEqual(fixture_image(2, 256, 0xe5, 1)[:256], fixture_image(2, 256, 0xe5, 1)[256:])
        with self.assertRaises(ValueError):
            fixture_image(1, 17, 0, 0)

    def test_cli_no_overwrite_and_manifests(self):
        with tempfile.TemporaryDirectory() as directory:
            root = init_workspace(Path(directory) / "materials")
            cli = Path(__file__).with_name("mtx-hdx-diagnose.py")
            command = [sys.executable, str(cli), "fixture", str(root), "test.raw", "--blocks", "3", "--block-size", "256"]
            subprocess.run(command, check=True, capture_output=True)
            manifest = verify_artifact(root / "synthetic/test.raw.json")
            self.assertEqual(manifest["parameters"]["blocks"], 3)
            self.assertNotEqual(subprocess.run(command, capture_output=True).returncode, 0)

    def test_cli_vectors_are_deterministic_and_bad_zip_is_reported(self):
        with tempfile.TemporaryDirectory() as directory:
            root = init_workspace(Path(directory) / "materials")
            cli = Path(__file__).with_name("mtx-hdx-diagnose.py")
            for name in ("first.json", "second.json"):
                subprocess.run([sys.executable, str(cli), "vectors", str(root), name],
                               check=True, capture_output=True)
            self.assertEqual((root / "synthetic/first.json").read_bytes(),
                             (root / "synthetic/second.json").read_bytes())
            bad = Path(directory) / "bad.zip"
            bad.write_bytes(b"not a zip")
            result = subprocess.run([sys.executable, str(cli), "inspect", str(bad), str(root), "bad"],
                                    capture_output=True, text=True)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("Error:", result.stderr)
            self.assertNotIn("Traceback", result.stderr)


if __name__ == "__main__":
    unittest.main()
