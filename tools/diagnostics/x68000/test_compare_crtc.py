import tempfile
import unittest
from pathlib import Path

from compare_crtc import compare, load_trace


class CrtcTraceTests(unittest.TestCase):
    def test_edges_and_tolerance(self):
        emulator = [(0, (1, 1, 0)), (10, (0, 1, 1)), (30, (0, 1, 1))]
        hardware = [(0, (1, 1, 0)), (12, (0, 1, 0)), (12 + 1, (0, 1, 1)), (30, (0, 1, 1))]
        self.assertEqual([], compare(emulator, hardware, 3))
        self.assertTrue(compare(emulator, hardware, 2))
        self.assertTrue(compare(emulator, [(0, (1, 1, 0)), (30, (1, 1, 0))], 3))

    def test_load_rejects_invalid_trace(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "trace.csv"
            path.write_text("cycle,gpip4,gpip6,gpip7\n0,1,1,0\n10,0,1,1\n", encoding="utf-8")
            self.assertEqual(2, len(load_trace(path)))
            path.write_text("cycle,gpip4,gpip6,gpip7\n0,1,1,0\n0,0,1,1\n", encoding="utf-8")
            with self.assertRaises(ValueError):
                load_trace(path)


if __name__ == "__main__":
    unittest.main()
