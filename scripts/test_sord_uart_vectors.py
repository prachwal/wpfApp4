"""Logical UART frame tests; no serial hardware is required."""

import unittest

from sord_uart_vectors import decode_bits, uart_bits, vectors


class UartVectorsTests(unittest.TestCase):
    def test_known_frames(self):
        self.assertEqual(uart_bits(0x55, 7, "even"), [0, 1, 0, 1, 0, 1, 0, 1, 0, 1])
        self.assertEqual(uart_bits(0xaa), [0, 0, 1, 0, 1, 0, 1, 0, 1, 1])
        for v in vectors():
            self.assertEqual(decode_bits(v["bits"], v["width"], v["parity"]),
                             {"byte": v["byte"], "parity_error": False, "framing_error": False})

    def test_bad_parity_and_stop(self):
        bits = uart_bits(0x55, 7, "even", 2)
        bits[-3] ^= 1
        bits[-1] = 0
        self.assertEqual(decode_bits(bits, 7, "even", 2),
                         {"byte": 0x55, "parity_error": True, "framing_error": True})
        for frame in (bits[:-1], [1] + bits[1:], [2] * len(bits)):
            with self.assertRaises(ValueError):
                decode_bits(frame, 7, "even", 2)

    def test_formats_and_ranges(self):
        for width in (5, 6, 7, 8):
            for parity in (None, "even", "odd"):
                for stop in (1, 2):
                    value = (1 << width) - 1
                    self.assertEqual(decode_bits(uart_bits(value, width, parity, stop), width, parity, stop)["byte"], value)
        for args in ((128, 7), (-1,), (0, 9), (0, 8, "mark"), (0, 8, None, 3)):
            with self.assertRaises(ValueError):
                uart_bits(*args)


if __name__ == "__main__":
    unittest.main()
