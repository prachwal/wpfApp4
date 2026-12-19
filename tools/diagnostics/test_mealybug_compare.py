import runpy
from pathlib import Path
import unittest

best_alignment = runpy.run_path(str(Path(__file__).with_name("mealybug-compare.py")))["best_alignment"]
revision_matches = runpy.run_path(str(Path(__file__).with_name("mealybug-compare.py")))["revision_matches"]
row_alignments = runpy.run_path(str(Path(__file__).with_name("mealybug-compare.py")))["row_alignments"]


class RevisionTests(unittest.TestCase):
    def test_only_differing_reference_pixels_are_classified(self):
        self.assertEqual(revision_matches([0, 0, 0, 1], [1, 1, 1, 1], [0, 1, 2, 0]),
                         {"blob": 1, "B": 1, "neither": 1})

    def test_rejects_mismatched_images(self):
        with self.assertRaises(ValueError):
            revision_matches([0], [1], [])


class AlignmentTests(unittest.TestCase):
    def test_row_alignment_distinguishes_shifted_and_unchanged_rows(self):
        expected = list(range(24))
        actual = expected[:12] + [23] + expected[12:23]
        rows = list(row_alignments(expected, actual, (12, 2), radius=2))
        self.assertEqual(rows[0], (0, 0, 0, 0))
        self.assertEqual(rows[1], (1, 1, 8, 0))

    def test_recovers_shift_without_using_borders(self):
        width, height = 12, 10
        expected = list(range(width * height))
        actual = [expected[(y * width + x - 1) % len(expected)]
                  for y in range(height) for x in range(width)]
        shift, unshifted, shifted = best_alignment(expected, actual, (width, height))
        self.assertEqual(shift, (1, 0))
        self.assertGreater(unshifted, 0)
        self.assertEqual(shifted, 0)

    def test_prefers_zero_shift_for_flat_images(self):
        shift, _, _ = best_alignment([0] * 64, [0] * 64, (8, 8))
        self.assertEqual(shift, (0, 0))


if __name__ == "__main__":
    unittest.main()
