#!/usr/bin/env python3
"""Byte-level and CLI regression tests for the Z80 assembler."""
import pathlib
import subprocess
import sys
import tempfile
import unittest

from engine import AsmError
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_z80 import assembler as z80


class Z80Tests(unittest.TestCase):
    def test_encodings(self):
        examples = {
            'NOP': '00', 'HALT': '76', 'EX AF,AF\' ; alternate': '08',
            'RETN': 'ED 45', 'RETI': 'ED 4D', 'NEG': 'ED 44',
            'LD BC,1234H': '01 34 12', 'LD (1234H),SP': 'ED 73 34 12',
            'LD A,I': 'ED 57', 'LD R,A': 'ED 4F', 'LDIR': 'ED B0',
            'LD IX,1234H': 'DD 21 34 12', 'LD (IY-128),42H': 'FD 36 80 42',
            'LD H,(IX+127)': 'DD 66 7F', 'LD (IY+0),L': 'FD 75 00',
            'ADD IX,SP': 'DD 39', 'ADC HL,DE': 'ED 5A',
            'BIT 7,(IX-1)': 'DD CB FF 7E', 'SET 0,(IY+1)': 'FD CB 01 C6',
            'RLC (HL)': 'CB 06', 'SRA A': 'CB 2F', 'RES 3,B': 'CB 98',
            'JP (IY)': 'FD E9', 'EX (SP),IX': 'DD E3',
            'IN A,(42H)': 'DB 42', 'OUT (C),D': 'ED 51',
            'RST 38H': 'FF', 'IM 2': 'ED 5E', 'SBC A,255': 'DE FF',
        }
        for source, expected in examples.items():
            with self.subTest(source=source):
                self.assertEqual(bytes.fromhex(expected), z80.assemble(source)[0])

    def test_relative_branches(self):
        for source, expected in (
            ('start: NOP\nJR NZ,start', '00 20 FD'),
            ('JR target\nNOP\ntarget: HALT', '18 01 00 76'),
            ('JR 129', '18 7F'),
            ('ORG 256\nDJNZ 130', '10 80'),
            ('JR 65410', '18 80'),
        ):
            with self.subTest(source=source):
                self.assertTrue(z80.assemble(source)[0].endswith(bytes.fromhex(expected)))
        for source in ('JR 130', 'JR 65409', 'JR PO,0', 'DJNZ 130'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                z80.assemble(source)

    def test_invalid_operands(self):
        for source in ('LD (HL),(HL)', 'LD (IX+128),A', 'BIT 8,A', 'BIT -1,A',
                       'LD A,256', 'LD HL,65536', 'RST 7', 'IM 3', 'ADD IX,HL',
                       'LD A,(IX-129)', 'PUSH SP', 'NOP 1', 'JP missing'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                z80.assemble(source)

    def test_cli(self):
        root = pathlib.Path(__file__).resolve().parents[4]
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory)
            source, output = path / 'test.asm', path / 'test.bin'
            source.write_text('LD A,42H\nHALT\n', encoding='utf-8')
            result = subprocess.run([sys.executable, str(root / 'tools/z80/asmz80.py'),
                                     str(source), '-o', str(output)], capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertEqual(bytes.fromhex('3E 42 76'), output.read_bytes())


if __name__ == '__main__':
    unittest.main()
