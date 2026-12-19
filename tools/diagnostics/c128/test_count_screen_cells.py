import unittest
from PIL import Image, ImageDraw
from count_screen_cells import count_cells


class CountScreenCellsTests(unittest.TestCase):
    def test_stops_at_first_unfilled_cell(self):
        image = Image.new("L", (40, 20))
        draw = ImageDraw.Draw(image)
        draw.rectangle((0, 0, 39, 9), fill=90)
        draw.rectangle((0, 10, 9, 19), fill=90)
        draw.rectangle((20, 10, 29, 19), fill=90)
        self.assertEqual(5, count_cells(image, 0, 0, 40, 20, 4, 2, 0.3))

    def test_rejects_empty_reference(self):
        with self.assertRaises(ValueError):
            count_cells(Image.new("L", (10, 10)), 0, 0, 10, 10, 1, 1, 0.3)
