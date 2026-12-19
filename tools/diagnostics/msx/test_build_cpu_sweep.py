import unittest

from build_cpu_sweep import assemble, source


class CpuSweepBuildTests(unittest.TestCase):
    def test_timing_sleds_and_records(self):
        image, _, symbols, _ = assemble(source())
        self.assertEqual(bytes(35), image[symbols["phase_sled"]:symbols["phase_end"]])
        for delay in range(9):
            start = symbols[f"write{delay}"]
            self.assertEqual(bytes.fromhex("D3 98") + bytes(delay) + bytes.fromhex("D3 98 C9"),
                             image[start:start + 5 + delay])
        records = image[symbols["records"]:]
        self.assertEqual(576 * 7 + 1, len(records))
        self.assertEqual(bytes((53, 6, 0, 0, 0, 0, 0)), records[:7])
        self.assertEqual(0, records[-1])


if __name__ == "__main__":
    unittest.main()
