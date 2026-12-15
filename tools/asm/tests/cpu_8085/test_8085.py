import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
from assemblers.cpu_8080 import assembler as i8080
from assemblers.cpu_8085 import assembler as i8085
from engine import AsmError


class Intel8085Tests(unittest.TestCase):
    def test_extensions(self):
        self.assertEqual(bytes.fromhex('20 30'), i8085.assemble('RIM\nSIM')[0])
        for source in ('RIM', 'SIM'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                i8080.assemble(source)


if __name__ == '__main__':
    unittest.main()
