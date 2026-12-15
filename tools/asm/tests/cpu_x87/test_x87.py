#!/usr/bin/env python3
"""x87 encoding, generation and addressing regressions."""
import pathlib
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_8086 import assembler as i8086
from assemblers.cpu_80286 import assembler as i80286
from assemblers.cpu_80386 import assembler as i80386
from assemblers.cpu_80486 import assembler as i80486
from engine import AsmError


class X87Tests(unittest.TestCase):
    def test_encodings(self):
        examples = (
            ('FWAIT', '9B'),
            ('FLD DWORD [BX+SI]', 'D9 00'),
            ('FLD QWORD [BX]', 'DD 07'),
            ('FLD TWORD [BP]', 'DB 6E 00'),
            ('FSTP TWORD [BX]', 'DB 3F'),
            ('FADD DWORD [BX]', 'D8 07'),
            ('FADD QWORD [BX]', 'DC 07'),
            ('FLD ST(7)', 'D9 C7'),
            ('FXCH ST(3)', 'D9 CB'),
            ('FADD ST(0),ST(3)', 'D8 C3'),
            ('FADD ST(3),ST(0)', 'DC C3'),
            ('FADDP ST(3),ST(0)', 'DE C3'),
            ('FCOMPP', 'DE D9'),
            ('FILD WORD [BX]', 'DF 07'),
            ('FILD DWORD [BX]', 'DB 07'),
            ('FILD QWORD [BX]', 'DF 2F'),
            ('FISTP QWORD [BX]', 'DF 3F'),
            ('FLD1', 'D9 E8'),
            ('FSQRT', 'D9 FA'),
            ('FNINIT', 'DB E3'),
            ('FINIT', '9B DB E3'),
            ('FNSTCW WORD [BX]', 'D9 3F'),
            ('FSTCW WORD [BX]', '9B D9 3F'),
        )
        for source, expected in examples:
            with self.subTest(source=source):
                self.assertEqual(bytes.fromhex(expected), i8086.assemble(source)[0])

    def test_generations(self):
        for cpu in (i80386, i80486):
            for bits, expected in ((16, '67 D9 44 8B 08'), (32, 'D9 44 8B 08')):
                with self.subTest(cpu=cpu.__name__, bits=bits):
                    self.assertEqual(bytes.fromhex(expected),
                                     cpu.assemble('FLD DWORD [EBX+ECX*4+8]', bits=bits)[0])
            self.assertEqual(bytes.fromhex('D9 FE'), cpu.assemble('FSIN')[0])
            self.assertEqual(bytes.fromhex('DF E0'), cpu.assemble('FNSTSW AX')[0])
        for cpu in (i8086, i80286):
            with self.subTest(cpu=cpu.__name__), self.assertRaises(AsmError):
                cpu.assemble('FSIN')
            with self.subTest(cpu=cpu.__name__), self.assertRaises(AsmError):
                cpu.assemble('FLD DWORD [EAX]')
        with self.assertRaises(AsmError):
            i8086.assemble('FNSTSW AX')
        self.assertEqual(bytes.fromhex('DF E0'), i80286.assemble('FNSTSW AX')[0])
        self.assertEqual(bytes.fromhex('9B DB E0'), i8086.assemble('FENI')[0])
        self.assertEqual(bytes.fromhex('DB E4'), i80286.assemble('FSETPM')[0])
        with self.assertRaises(AsmError):
            i80386.assemble('FSETPM')

    def test_invalid_operands(self):
        for source in ('FLD ST(8)', 'FLD ST(-1)', 'FLD BYTE [BX]',
                       'FLD [BX]', 'FADD TWORD [BX]', 'FISTP BYTE [BX]',
                       'FADD ST(1),ST(2)', 'FLD DWORD [BX+EAX]',
                       'FSQRT EAX', 'FNINIT AX'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                i8086.assemble(source)

    def test_selected_fpu(self):
        self.assertEqual(bytes.fromhex('D9 E8'), i80486.assemble('FLD1', fpu='8087')[0])
        self.assertEqual(bytes.fromhex('67 D9 00'), i80486.assemble(
            'FLD DWORD [BX+SI]', fpu='80287')[0])
        with self.assertRaises(AsmError):
            i80486.assemble('FSIN', fpu='80287')
        with self.assertRaises(AsmError):
            i80486.assemble('FLD1', fpu='none')
        with self.assertRaises(AsmError):
            i8086.assemble('FLD1', fpu='80387')
        self.assertEqual(bytes.fromhex('90'), i80486.assemble('NOP', fpu='none')[0])

    def test_labels_and_wait(self):
        source = chr(10).join(('FLD DWORD [value]', 'FSTCW WORD [value]', 'value: DW 0'))
        self.assertEqual(bytes.fromhex('D9 06 09 00 9B D9 3E 09 00 00 00'), i8086.assemble(source)[0])

    def test_cli(self):
        root = pathlib.Path(__file__).resolve().parents[4]
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory)
            source, output = path / 'test.asm', path / 'test.bin'
            source.write_text('FLD1' + chr(10) + 'FSQRT', encoding='utf-8')
            result = subprocess.run([sys.executable, str(root / 'tools/i80486/asm80486.py'),
                                     str(source), '-o', str(output)], capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertEqual(bytes.fromhex('D9 E8 D9 FA'), output.read_bytes())
            source.write_text('FSIN', encoding='utf-8')
            result = subprocess.run([sys.executable, str(root / 'tools/i80486/asm80486.py'),
                                     '--fpu', '80287', str(source), '-o', str(output)],
                                    capture_output=True, text=True)
            self.assertNotEqual(0, result.returncode)


if __name__ == '__main__':
    unittest.main()
