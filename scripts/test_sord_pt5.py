"""Tests for the candidate PT-5 graphics preview; all input is synthetic."""

from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest
import zlib

from sord_pt5 import parse, pixels, png
from material_manifest import init_workspace, verify_artifact


def block(columns):
    return b"\x1bK" + len(columns).to_bytes(2, "little") + columns


class SordPt5Tests(unittest.TestCase):
    def test_lossless_unknowns_and_controls_in_payload(self):
        source = b"X\x1b?" + block(b"\x1b\r\n\x0c\x00") + b"\r\n\xff"
        tokens = parse(source)
        self.assertEqual(bytes.fromhex("".join(t["raw"] for t in tokens)), source)
        self.assertEqual(tokens[3]["columns"], "1b0d0a0c00")
        self.assertEqual(tokens[-1]["type"], "unclassified")
        self.assertEqual(parse(b""), [])

    def test_truncation_and_length(self):
        for source in (b"\x1bK", b"\x1bK\x01", b"\x1bK\x02\x00\x80"):
            with self.subTest(source=source), self.assertRaisesRegex(ValueError, "at 0"):
                parse(source)
        tokens = parse(block(bytes(256)) + block(b""))
        self.assertEqual(len(bytes.fromhex(tokens[0]["columns"])), 256)
        self.assertEqual(tokens[1]["columns"], "")
        for size in (1, 7, 8, 9, 255, 256):
            with self.subTest(size=size):
                self.assertEqual(len(bytes.fromhex(parse(block(bytes(size)))[0]["columns"])), size)

    def test_bit_order_blocks_and_cursor(self):
        tokens = parse(block(bytes([0x80, 0x01])) + block(bytes([0x42])) + b"\r\n" + block(bytes([0xff])))
        width, height, ink = pixels(tokens)
        self.assertEqual((width, height), (3, 20))
        self.assertEqual(ink, {(0, 0), (1, 7), (2, 1), (2, 6)} | {(0, y) for y in range(12, 20)})
        _, _, reversed_ink = pixels(tokens, False)
        self.assertEqual(reversed_ink, {(x, 7-y if y < 8 else y) for x, y in ink})
        _, _, overprint = pixels(parse(block(b"\x80") + b"\r" + block(b"\x01")))
        self.assertEqual(overprint, {(0, 0), (0, 7)})

    def test_png_is_deterministic_and_unaliased(self):
        image = png(*pixels(parse(block(b"\x80\x01"))))
        self.assertEqual(image, png(*pixels(parse(block(b"\x80\x01")))))
        self.assertTrue(image.startswith(b"\x89PNG\r\n\x1a\n"))
        pos, payload = 8, bytearray()
        while pos < len(image):
            size = struct.unpack_from(">I", image, pos)[0]
            name, data = image[pos+4:pos+8], image[pos+8:pos+8+size]
            self.assertEqual(zlib.crc32(name + data), struct.unpack_from(">I", image, pos+8+size)[0])
            if name == b"IDAT":
                payload.extend(data)
            pos += 12 + size
        rows = zlib.decompress(payload)
        self.assertEqual(len(rows), 8 * 3)
        self.assertEqual(rows[:3], bytes([0, 0, 255]))
        self.assertEqual(rows[-3:], bytes([0, 255, 0]))

    def test_cli_writes_verified_manifests_without_overwrite(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            workspace = init_workspace(root / "materials")
            source = root / "stream.bin"
            source.write_bytes(block(b"\x80\x01") + b"\xff")
            cli = Path(__file__).with_name("render-sord-pt5.py")
            command = [sys.executable, str(cli), str(source), str(workspace), "sample", "--kind", "synthetic_fixture"]
            subprocess.run(command, check=True, capture_output=True)
            for name in ("sample.jsonl", "sample-msb.png", "sample-lsb.png"):
                manifest = verify_artifact(workspace / "synthetic" / (name + ".json"))
                self.assertEqual(manifest["kind"], "synthetic_fixture")
            before = (workspace / "synthetic" / "sample-msb.png").read_bytes()
            self.assertNotEqual(subprocess.run(command, capture_output=True).returncode, 0)
            self.assertEqual((workspace / "synthetic" / "sample-msb.png").read_bytes(), before)


if __name__ == "__main__":
    unittest.main()
