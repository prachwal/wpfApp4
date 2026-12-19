import unittest

from compare_access import differences, parse


class CompareAccessTests(unittest.TestCase):
    def test_parse_wrapped_output(self):
        groups = ["12802FFF"] * 8
        self.assertEqual(len(parse("SYS 7424\n" + "\n".join(groups) + "\nREADY.")), 8)
        with self.assertRaises(ValueError):
            parse(" ".join(groups[:-1]))

    def test_compare_fields(self):
        reference = parse(" ".join(["12802FFF"] * 8))
        observed = reference.copy()
        observed[4] = bytes.fromhex("13A03000")
        self.assertEqual(list(differences(reference, observed)), [
            "read 1 data: reference 12, observed 13",
            "read 1 vblank: reference 0, observed 20",
            "read 1 address: reference 2FFF, observed 3000",
        ])


if __name__ == "__main__":
    unittest.main()
