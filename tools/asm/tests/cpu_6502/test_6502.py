import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
from assemblers.cpu_6502 import assembler as cpu
from engine import AsmError


class Mos6502Tests(unittest.TestCase):
    def test_addressing(self):
        self.assertEqual(bytes.fromhex('A9 42 A5 10 AD 34 12'),
                         cpu.assemble('LDA #$42\nLDA $10\nLDA $1234')[0])

    def test_branch_range(self):
        with self.assertRaises(AsmError):
            cpu.assemble('BNE $0200')


if __name__ == '__main__':
    unittest.main()
