import unittest

from compare_write_sweep import differences, parse


def sweep(first_write):
    return " ".join(f"{i:02X}{0x80 if i >= first_write else 0:02X}"
                    f"{int(i >= first_write):02X}{0xA5 if i >= first_write else 0x5A:02X}"
                    for i in range(17))


class WriteSweepTests(unittest.TestCase):
    def test_equal_and_different_sweeps(self):
        reference = parse(sweep(8))
        self.assertEqual([], list(differences(reference, reference)))
        changes = list(differences(reference, parse(sweep(9))))
        self.assertEqual(3, len(changes))
        self.assertTrue(all("Sample 8" in change for change in changes))

    def test_rejects_missing_or_inconsistent_records(self):
        with self.assertRaises(ValueError):
            parse(sweep(8).split(" ", 1)[1])
        with self.assertRaises(ValueError):
            parse(sweep(8).replace("088001A5", "098000A5"))

    def test_unexpected_hardware_data_is_reported(self):
        reference = parse(sweep(8))
        observed = parse(sweep(8).replace("088001A5", "08800042"))
        changes = list(differences(reference, observed))
        self.assertEqual(2, len(changes))
        self.assertTrue(all("Sample 8" in change for change in changes))


if __name__ == "__main__":
    unittest.main()
