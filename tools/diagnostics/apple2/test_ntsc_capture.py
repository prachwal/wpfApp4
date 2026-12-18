import contextlib
import csv
import io
from pathlib import Path
import tempfile
import unittest

import ntsc_capture


class NtscCaptureTests(unittest.TestCase):
    def test_listing_matches_pattern(self):
        listing = Path(__file__).with_name("NTSC-PATTERN.bas").read_text(encoding="ascii")
        self.assertEqual(listing, ntsc_capture.basic_listing(ntsc_capture.pattern()))
        data = [int(value) for line in listing.splitlines() if " DATA " in line
                for value in line.split(" DATA ")[1].split(",")]
        self.assertEqual(data, [value for band in ntsc_capture.pattern() for value in band])

    def test_half_pixel_delay_and_clipping(self):
        row = [0] * 40
        row[0], row[-1] = 0xC0, 0xC0
        samples = ntsc_capture.waveform(row)
        self.assertEqual(samples[12:16], [0, 1, 1, 0])
        self.assertEqual(samples[-2:], [0, 1])

    def test_compare_recovers_gain_offset_and_lag(self):
        bands = [ntsc_capture.waveform(row) for row in ntsc_capture.pattern()]
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "capture.csv"
            with path.open("w", newline="", encoding="ascii") as output:
                writer = csv.writer(output)
                writer.writerow(("line", "sample", "level"))
                for line in range(ntsc_capture.LINES):
                    reference = bands[line // 24]
                    for x in range(ntsc_capture.SAMPLES):
                        level = reference[x - 2] if x >= 2 else 0
                        writer.writerow((line, x, 0.2 + 0.7 * level))
            result = io.StringIO()
            with contextlib.redirect_stdout(result):
                ntsc_capture.compare(path)
            self.assertIn("lag: 2; gain: 0.7; offset: 0.2", result.getvalue())

    def test_receiver_fit_recovers_known_filter(self):
        bands = [[ntsc_capture.filter_chroma(axis, 6) for axis in ntsc_capture.chroma(row)]
                 for row in ntsc_capture.pattern()]
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "receiver.csv"
            with path.open("w", newline="", encoding="ascii") as output:
                writer = csv.writer(output)
                writer.writerow(("line", "pixel", "i", "q"))
                for line in range(ntsc_capture.LINES):
                    i, q = bands[line // 24]
                    for pixel in range(ntsc_capture.SAMPLES // 2):
                        writer.writerow((line, pixel, i[pixel] * 2 + 0.1, q[pixel] * 3 - 0.2))
            result = io.StringIO()
            with contextlib.redirect_stdout(result):
                ntsc_capture.fit_receiver(path)
            self.assertIn("Best binomial order: 6;", result.getvalue())


if __name__ == "__main__":
    unittest.main()
