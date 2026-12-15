#!/usr/bin/env python3
"""Byte-level and CLI regression tests for the Game Boy SM83 assembler."""
import pathlib
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_sm83 import assembler as sm83
from compare_sm83 import cases
from engine import AsmError


class SM83Tests(unittest.TestCase):
    def test_opcode_coverage(self):
        encodings = [sm83.assemble(source)[0] for source in cases()]
        illegal = {0xD3, 0xDB, 0xDD, 0xE3, 0xE4, 0xEB, 0xEC, 0xED, 0xF4, 0xFC, 0xFD}
        self.assertEqual(set(range(256)) - illegal, {data[0] for data in encodings})
        self.assertEqual(set(range(256)), {data[1] for data in encodings if data[0] == 0xCB})

    def test_encodings(self):
        examples = {
            'STOP': '10 00', 'RETI': 'D9', 'LD [4660],SP': '08 34 12',
            'LD A,[HL+]': '2A', 'LD [HL-],A': '32', 'LDH A,[0xFF80]': 'F0 80',
            'LDH [C],A': 'E2', 'LD HL,SP-128': 'F8 80', 'ADD SP,127': 'E8 7F',
            'SWAP [HL]': 'CB 36', 'BIT 7,A': 'CB 7F', 'SET 0,B': 'CB C0',
            'RST 0x38': 'FF', 'JP HL': 'E9',
        }
        for source, expected in examples.items():
            with self.subTest(source=source):
                self.assertEqual(bytes.fromhex(expected), sm83.assemble(source)[0])

    def test_relative_branches(self):
        for source, expected in (
            ('start: NOP\nJR NZ,start', '00 20 FD'),
            ('JR target\nNOP\ntarget: HALT', '18 01 00 76'),
            ('JR 129', '18 7F'),
            ('ORG 256\nJR 130', '18 80'),
            ('JR 65410', '18 80'),
        ):
            with self.subTest(source=source):
                self.assertTrue(sm83.assemble(source)[0].endswith(bytes.fromhex(expected)))

    def test_invalid_operands(self):
        for source in ('LD [HL],[HL]', 'LD A,256', 'LD BC,65536', 'LDH A,[0xFEFF]',
                       'ADD SP,128', 'LD HL,SP-129', 'BIT 8,A', 'RST 7', 'PUSH SP',
                       'JR 130', 'JR 65409', 'JR PO,0', 'JP missing', 'NOP 1'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                sm83.assemble(source)

    def test_cli(self):
        root = pathlib.Path(__file__).resolve().parents[4]
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory)
            source, output = path / 'test.asm', path / 'test.bin'
            source.write_text('LD A,0x42\nHALT\n', encoding='utf-8')
            result = subprocess.run([sys.executable, str(root / 'tools/sm83/asmsm83.py'),
                                     str(source), '-o', str(output)], capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertEqual(bytes.fromhex('3E 42 76'), output.read_bytes())


if __name__ == '__main__':
    unittest.main()
