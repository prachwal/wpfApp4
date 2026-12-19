import contextlib
import csv
import io
from pathlib import Path
import tempfile
import unittest

import ntsc_capture


class NtscCaptureTests(unittest.TestCase):
    def test_sync_measures_line_width_and_frame_length(self):
        samples = []
        period = ntsc_capture.LINE_SECONDS
        for line in range(3 * 262):
            start = line * period + 1e-6
            width = 55e-6 if 224 <= line % 262 < 228 else 4.7e-6
            samples.extend(((start - 1e-9, 0.5), (start + 1e-9, 0.0),
                            (start + width - 1e-9, 0.0), (start + width + 1e-9, 0.5)))
        result = ntsc_capture.analyze_sync(samples, 0.25)
        self.assertAlmostEqual(result["line_seconds"], period, places=12)
        self.assertAlmostEqual(result["sync_seconds"], 4.7e-6, places=12)
        self.assertEqual(result["frame_lines"], [262, 262])
        self.assertEqual(result["vertical_groups"], 3)

    def test_sync_rejects_unordered_or_missing_pulses(self):
        with self.assertRaises(ValueError):
            ntsc_capture.analyze_sync([(1, 0.5), (0, 0)], 0.25)
        with self.assertRaises(ValueError):
            ntsc_capture.analyze_sync([(0, 0.5), (1e-6, 0.5)], 0.25)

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
        bands = [[ntsc_capture.filter_chroma(axis, 11) for axis in ntsc_capture.chroma(row)]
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
            self.assertIn("Best binomial order: 11;", result.getvalue())

    def test_odd_order_filter_matches_decoder_tap_alignment(self):
        impulse = [0] * 25
        impulse[12] = 1
        filtered = ntsc_capture.filter_chroma(impulse, 11)
        weights = [1, 11, 55, 165, 330, 462, 462, 330, 165, 55, 11, 1]
        self.assertEqual(filtered[7:19], [weight / 2048 for weight in weights])
        self.assertEqual(sum(filtered), 1)


if __name__ == "__main__":
    unittest.main()
