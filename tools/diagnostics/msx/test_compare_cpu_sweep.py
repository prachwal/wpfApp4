import csv
from pathlib import Path
import tempfile
import unittest

from compare_cpu_sweep import FIELDS, read_sweep


class CpuSweepTests(unittest.TestCase):
    def test_reads_complete_sweep_and_rejects_duplicate(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "sweep.csv"
            with path.open("w", newline="") as stream:
                writer = csv.writer(stream)
                writer.writerow(FIELDS)
                for screen in range(5, 9):
                    for mask in (0, 2):
                        for delay in range(9):
                            for phase in range(8):
                                writer.writerow((screen, mask, delay, phase, "A5", "00"))
            self.assertEqual((0xA5, 0), read_sweep(path)[5, 0, 0, 0])
            with path.open("a", newline="") as stream:
                csv.writer(stream).writerow((5, 0, 0, 0, "A5", "00"))
            with self.assertRaises(ValueError):
                read_sweep(path)


if __name__ == "__main__":
    unittest.main()
