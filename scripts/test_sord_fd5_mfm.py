"""Synthetic HxC/MFM fixtures; no firmware or disk images are distributed."""

from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest

from material_manifest import init_workspace, verify_artifact
from sord_fd5_mfm import crc_ok, decode_hxc, decode_track, export_fd5, read_field

CLI = Path(__file__).with_name("convert-sord-fd5-mfm.py")


def reference_crc(data):
    crc = 0xffff
    for value in data:
        crc ^= value << 8
        for _ in range(8):
            crc = ((crc << 1) ^ (0x1021 if crc & 0x8000 else 0)) & 0xffff
    return crc


def encode_mfm(data, previous=1):
    output = bytearray()
    for value in data:
        word = 0
        for bit in range(7, -1, -1):
            current = (value >> bit) & 1
            word = (word << 2) | ((1 ^ (previous | current)) << 1) | current
            previous = current
        output.extend(word.to_bytes(2, "big"))
    return bytes(output)


def field(mark, data, bad_crc=False):
    payload = bytes([mark]) + data
    crc = reference_crc(b"\xa1\xa1\xa1" + payload) ^ int(bad_crc)
    return bytes.fromhex("448944894489") + encode_mfm(payload + crc.to_bytes(2, "big"))


def synthetic_track(c, h, bad=None, deleted=False):
    track = bytearray(b"\x00" * 16)
    for r in range(1, 17):
        track.extend(field(0xfe, bytes([c, h, r, 1]), bad == ("id", r)))
        track.extend(b"\x00" * 16)
        data = bytes([c, h, r, 1]) + bytes(range(252))
        track.extend(field(0xf8 if deleted else 0xfb, data, bad == ("data", r)))
        track.extend(b"\x00" * 16)
    # Rotate by three cells to exercise non-byte-aligned marks and index wrap.
    return bytes(((a << 3) & 255) | (b >> 5) for a, b in zip(track, track[1:] + track[:1]))


def synthetic_hxc(heads, cylinders=40, bad=None):
    tracks = [(c, h, synthetic_track(c, h, bad if c == 0 and h == 0 else None))
              for c in range(cylinders) for h in range(heads)]
    offset = 19 + 11 * len(tracks)
    table, data = bytearray(), bytearray()
    for c, h, track in tracks:
        table.extend(struct.pack("<HBII", c, h, len(track), offset + len(data)))
        data.extend(track)
    return struct.pack("<7sHBHHBI", b"HXCMFM\0", cylinders, heads, 300, 250, 0, 19) + table + data


class SordFd5MfmTests(unittest.TestCase):
    def test_crc_reference_and_corruption(self):
        self.assertEqual(reference_crc(b"123456789"), 0x29b1)
        payload = b"\xfe\x00\x00\x01\x01"
        crc = reference_crc(b"\xa1\xa1\xa1" + payload).to_bytes(2, "big")
        self.assertTrue(crc_ok(payload + crc))
        self.assertFalse(crc_ok(payload + bytes([crc[0], crc[1] ^ 1])))
        for which in ("id", "data"):
            records = decode_hxc(synthetic_hxc(1, 1, (which, 3)))
            self.assertFalse(records[2]["crc_ok"])
            self.assertFalse(records[2][which + "_crc_ok"])
            with self.assertRaises(ValueError):
                export_fd5(records, 1)

    def test_both_geometries_and_head_order(self):
        for heads in (1, 2):
            with self.subTest(heads=heads):
                records = decode_hxc(synthetic_hxc(heads))
                self.assertEqual(len(records), 40 * heads * 16)
                self.assertTrue(all(r["crc_ok"] for r in records))
                image = export_fd5(reversed(records), heads)
                self.assertEqual(len(image), 163840 * heads)
                for c, h, r in ((0, 0, 1), (0, heads - 1, 16), (39, heads - 1, 16)):
                    at = ((c * heads + h) * 16 + r - 1) * 256
                    self.assertEqual(image[at:at + 4], bytes([c, h, r, 1]))
                with self.assertRaises(ValueError):
                    export_fd5(records[:-1], heads)
                with self.assertRaises(ValueError):
                    export_fd5(records + records[:1], heads)
                records[0]["side"] = 1 - records[0]["side"]
                with self.assertRaises(ValueError):
                    export_fd5(records, heads)

    def test_deleted_unknown_crc_and_bad_container(self):
        records = decode_track(synthetic_track(0, 0, deleted=True), 0, 0, 0)
        self.assertTrue(all(r["deleted"] for r in records))
        with self.assertRaises(ValueError):
            export_fd5(records, 1)
        records[0]["deleted"] = False
        records[0]["crc_ok"] = None
        with self.assertRaises(ValueError):
            export_fd5(records, 1)
        image = bytearray(synthetic_hxc(1, 1))
        for bad in (b"", b"not an HxC image", bytes(image[:20])):
            with self.assertRaises(ValueError):
                decode_hxc(bad)
        image[19 + 7:19 + 11] = (1).to_bytes(4, "little")
        with self.assertRaises(ValueError):
            decode_hxc(image)
        with self.assertRaises(ValueError):
            decode_track(bytes(200), 0, 0, 0)

    def test_index_wrap_and_invalid_clock(self):
        track = synthetic_track(0, 0)
        rotated = track[20:] + track[:20]
        self.assertEqual(len(decode_track(rotated, 0, 0, 0)), 16)
        broken = bytearray(bytes.fromhex("448944894489") + encode_mfm(b"\xfe"))
        broken[6] ^= 0x80  # Flip a clock bit without changing the data bits.
        with self.assertRaises(ValueError):
            read_field(broken, 0, 1)

    def test_cli_provenance_and_bad_crc(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            workspace = init_workspace(root / "work")
            source = root / "synthetic.mfm"
            source.write_bytes(synthetic_hxc(1))
            command = [sys.executable, CLI, "decode", source, workspace, "sectors.jsonl",
                       "--kind", "synthetic_fixture"]
            subprocess.run(command, check=True, capture_output=True)
            sidecar = workspace / "synthetic" / "sectors.jsonl.json"
            self.assertEqual(verify_artifact(sidecar)["kind"], "synthetic_fixture")
            subprocess.run([sys.executable, CLI, "export", sidecar, workspace, "disk.fd5", "--heads", "1"],
                           check=True, capture_output=True)
            self.assertEqual(verify_artifact(workspace / "synthetic" / "disk.fd5.json")["fingerprint"]["size"], 163840)
            self.assertEqual(len((workspace / "synthetic" / "sectors.jsonl").read_text().splitlines()), 640)
            source.write_bytes(synthetic_hxc(1, 1, ("data", 1)))
            result = subprocess.run(command[:-3] + ["bad.jsonl", "--kind", "synthetic_fixture"],
                                    capture_output=True)
            self.assertNotEqual(result.returncode, 0)
            self.assertFalse((workspace / "synthetic" / "bad.jsonl").exists())
            result = subprocess.run(command + ["--check-cf5g"], capture_output=True)
            self.assertNotEqual(result.returncode, 0)


if __name__ == "__main__":
    unittest.main()
