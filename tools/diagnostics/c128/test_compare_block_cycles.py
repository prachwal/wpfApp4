import unittest

from compare_block_cycles import differences, parse


class BlockCyclesTests(unittest.TestCase):
    def test_decodes_both_sleds_and_timeout(self):
        values = [5, 161, 160, 161] + [0] * 28 + [3, 160, 161, 161] + [0] * 28
        result = parse(" ".join(f"{value:02X}" for value in values))
        self.assertEqual([9, 323, 320, None], result[:4])

    def test_rejects_bad_record(self):
        with self.assertRaises(ValueError):
            parse("00 " * 63)
        with self.assertRaises(ValueError):
            parse("FF " * 64)

    def test_labels_copy_and_fill(self):
        reference = [0] * 32
        observed = reference.copy()
        observed[3] = 4
        observed[31] = None
        self.assertEqual(["fill 8 bytes: reference 0, observed 4",
                          "copy 256 bytes: reference 0, observed None"],
                         list(differences(reference, observed)))


if __name__ == "__main__":
    unittest.main()
