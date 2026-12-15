#!/usr/bin/env python3
"""Byte-level and CLI regression tests for Intel 80386."""
import pathlib
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_80386 import assembler as i80386
from engine import AsmError


class Intel80386Tests(unittest.TestCase):
    def test_encodings(self):
        examples = (
            (32, 'MOV EAX,12345678H', 'B8 78 56 34 12'),
            (16, 'MOV EAX,12345678H', '66 B8 78 56 34 12'),
            (32, 'MOV AX,[BX+SI]', '67 66 8B 00'),
            (16, 'MOV EAX,[EBX+ECX*4+8]', '67 66 8B 44 8B 08'),
            (32, 'MOV EDX,[ESP]', '8B 14 24'),
            (32, 'MOV EAX,[EBP]', '8B 45 00'),
            (32, 'MOV CR3,EAX', '0F 22 D8'),
            (32, 'MOV EAX,CR3', '0F 20 D8'),
            (32, 'SETNZ AL', '0F 95 C0'),
            (32, 'MOVZX EAX,BYTE [EBX]', '0F B6 03'),
            (32, 'BSF EAX,EBX', '0F BC C3'),
            (32, 'SHLD EAX,EDX,CL', '0F A5 D0'),
            (32, 'BT EAX,3', '0F BA E0 03'),
            (32, 'REP MOVSW', '66 F3 A5'),
            (16, 'LOCK ADD DWORD [EBX],1', '67 F0 66 83 03 01'),
        )
        for bits, source, expected in examples:
            with self.subTest(bits=bits, source=source):
                self.assertEqual(bytes.fromhex(expected), i80386.assemble(source, bits=bits)[0])

    def test_branches(self):
        for bits, expected in ((16, '0F 84 00 00 90'), (32, '0F 84 00 00 00 00 90')):
            with self.subTest(bits=bits):
                source = 'JZ NEAR target' + chr(10) + 'target: NOP'
                self.assertEqual(bytes.fromhex(expected), i80386.assemble(source, bits=bits)[0])
        self.assertEqual(bytes.fromhex('E9 FC FF'), i80386.assemble('JMP NEAR 0FFFFH', bits=16)[0])
        self.assertEqual(bytes.fromhex('74 FD'), i80386.assemble('JZ SHORT 0FFFFH', bits=16)[0])

    def test_32_bit_expressions_and_origin(self):
        source = chr(10).join(('VALUE EQU 12345678H', 'MOV EAX,VALUE', 'DW VALUE', 'DD VALUE'))
        self.assertEqual(bytes.fromhex('B8 78 56 34 12 78 56 78 56 34 12'), i80386.assemble(source)[0])
        source = chr(10).join(('ORG 10000H', 'start: MOV EAX,start', 'JMP NEAR start'))
        data, _, symbols, _ = i80386.assemble(source)
        self.assertEqual(0x10000, symbols['start'])
        self.assertEqual(bytes.fromhex('B8 00 00 01 00 E9 F6 FF FF FF'), data[0x10000:])

    def test_invalid_operands(self):
        for source in ('BSWAP EAX', 'CPUID', 'MOV EAX,CR1', 'MOV EAX,[EAX+BX]',
                       'MOV EAX,[ESP*2]', 'MOV EAX,[EAX+ECX*3]',
                       'MOV AL,256', 'MOV EAX,4294967296', 'SETZ EAX',
                       'MOVZX AX,EAX', 'SHLD EAX,EDX,256'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                i80386.assemble(source, bits=32)

    def test_cli(self):
        root = pathlib.Path(__file__).resolve().parents[4]
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory)
            source, output = path / 'test.asm', path / 'test.bin'
            source.write_text('MOV EAX,1234H' + chr(10), encoding='utf-8')
            for bits, expected in ((16, '66 B8 34 12 00 00'), (32, 'B8 34 12 00 00')):
                with self.subTest(bits=bits):
                    result = subprocess.run([sys.executable, str(root / 'tools/i80386/asm80386.py'),
                                             '--bits', str(bits), str(source), '-o', str(output)],
                                            capture_output=True, text=True)
                    self.assertEqual(0, result.returncode, result.stderr)
                    self.assertEqual(bytes.fromhex(expected), output.read_bytes())


if __name__ == '__main__':
    unittest.main()
