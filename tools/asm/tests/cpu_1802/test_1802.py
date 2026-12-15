import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
from assemblers.cpu_1802 import assembler as cpu
from engine import AsmError


class Cdp1802Tests(unittest.TestCase):
    def test_registers_and_immediates(self):
        self.assertEqual(bytes.fromhex('F8 42 A3 83'), cpu.assemble('LDI $42\nPLO R3\nGLO R3')[0])

    def test_register_range(self):
        with self.assertRaises(AsmError):
            cpu.assemble('INC R16')


if __name__ == '__main__':
    unittest.main()
