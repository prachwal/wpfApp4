import array
import math
from pathlib import Path
import random
import tempfile
import unittest
import wave

from compare_audio import align, channel_stats, lag_drift_ppm, read_wav, window_lags


class AudioComparisonTests(unittest.TestCase):
    def test_window_lags_detect_clock_drift(self):
        rng = random.Random(7)
        reference = [rng.randrange(-10000, 10000) for _ in range(8000)]
        recorded = []
        for window in range(4):
            block = reference[window * 2000:(window + 1) * 2000]
            lag = window * 2
            recorded.extend(([0] * lag + block)[:2000])
        results = window_lags(reference, recorded, 10, 4)
        self.assertEqual([lag for _, lag, _ in results], [0, 2, 4, 6])
        self.assertAlmostEqual(1000, lag_drift_ppm(results))
        with self.assertRaises(ValueError):
            window_lags(reference[:40], recorded[:40], 10, 4)

    def test_alignment_recovers_delay(self):
        rng = random.Random(42)
        reference = [rng.randrange(-10000, 10000) for _ in range(5000)]
        recorded = [0] * 17 + reference[:-17]
        lag, score = align(reference, recorded, 30)
        self.assertEqual(17, lag)
        self.assertAlmostEqual(1, score)

    def test_tone_statistics(self):
        samples = [round(10000 * math.sin(2 * math.pi * 440 * i / 44100)) for i in range(44100)]
        mean, rms, frequency = channel_stats(samples, 44100)
        self.assertAlmostEqual(0, mean, delta=1)
        self.assertAlmostEqual(7071, rms, delta=1)
        self.assertAlmostEqual(440, frequency, delta=0.1)

    def test_stereo_pcm_read(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "test.wav"
            with wave.open(str(path), "wb") as wav:
                wav.setparams((2, 2, 44100, 0, "NONE", "not compressed"))
                wav.writeframes(bytes((1, 0, 2, 0, 3, 0, 4, 0)))
            rate, channels = read_wav(path)
            self.assertEqual(44100, rate)
            self.assertEqual([array.array("h", [1, 3]), array.array("h", [2, 4])], channels)


if __name__ == "__main__":
    unittest.main()
