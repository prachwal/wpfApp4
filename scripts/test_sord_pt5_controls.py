import unittest

from sord_pt5_summary import check_listing, check_output, summarize


class SordPt5ControlsTests(unittest.TestCase):
    def test_listing_checks_blocks_and_terminators(self):
        block = bytes.fromhex("1b4b0800007e8888887e0000")
        check_listing("A", b"a\r\n", block + b"\r\n")
        for data in (block, block + b"\n", block + block + b"\r\n"):
            with self.subTest(data=data), self.assertRaises(ValueError):
                check_listing("A", b"a\r\n", data)
        with self.assertRaises(ValueError):
            check_listing("A", b"b\r\n", block + b"\r\n")

    def test_summary_preserves_unknowns_and_controls(self):
        data = bytes.fromhex("1b4b020080010d0a0c")
        self.assertEqual(summarize(data), {
            "bytes": 9, "block_lengths": {2: 1}, "controls": {"cr": 1, "lf": 1},
            "unclassified_bytes": 1, "first_block": "8001", "last_block": "8001",
        })

    def test_output_controls_and_wrapping(self):
        block = bytes.fromhex("1b4b0800007e8888887e0000")
        check_output(1, 13, b"\r\n", b"\r\n")
        check_output(2, 65, b"AA", block * 2)
        check_output(10, 65, b"AAAAA\r\nAAAAA", block * 5 + b"\r\n" + block * 5)
        with self.assertRaises(ValueError):
            check_output(2, 65, b"AA", block)


if __name__ == "__main__":
    unittest.main()
