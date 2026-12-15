#!/usr/bin/env python3
"""Byte-level and CLI regression tests for Intel 80286."""
import pathlib
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_80286 import assembler as i80286
from engine import AsmError


class Intel80286Tests(unittest.TestCase):
    def test_encodings(self):
        examples = {
            'PUSHA': '60', 'POPA': '61', 'BOUND AX,[BX]': '62 07',
            'ARPL AX,BX': '63 D8', 'PUSH -1': '6A FF', 'PUSH 128': '68 80 00',
            'IMUL AX,BX,5': '6B C3 05', 'IMUL DX,WORD [BX],256': '69 17 00 01',
            'SHL AX,2': 'C1 E0 02', 'ENTER 1234H,3': 'C8 34 12 03',
            'LEAVE': 'C9', 'INSB': '6C', 'INSW': '6D', 'OUTSB': '6E', 'OUTSW': '6F',
            'LAR AX,BX': '0F 02 C3', 'LSL DX,[BP+SI+4]': '0F 03 52 04',
            'SGDT [BX]': '0F 01 07', 'LGDT [BX]': '0F 01 17',
            'LIDT [BP]': '0F 01 5E 00', 'SLDT AX': '0F 00 C0',
            'STR AX': '0F 00 C8', 'LLDT AX': '0F 00 D0', 'LTR AX': '0F 00 D8',
            'VERR AX': '0F 00 E0', 'VERW AX': '0F 00 E8', 'SMSW AX': '0F 01 E0',
            'LMSW AX': '0F 01 F0', 'CLTS': '0F 06',
            'MOV AX,1234H': 'B8 34 12', 'RET 4': 'C2 04 00',
        }
        for source, expected in examples.items():
            with self.subTest(source=source):
                self.assertEqual(bytes.fromhex(expected), i80286.assemble(source)[0])

    def test_invalid_operands(self):
        for source in ('PUSHA 1', 'BOUND AX,BX', 'ARPL AL,BX', 'LAR AL,BX',
                       'SGDT AX', 'LGDT AX', 'LLDT AL', 'ENTER 65536,0',
                       'ENTER 0,256', 'PUSH 65536', 'SHL AX,256',
                       'IMUL AX,BX,65536', 'MOV EAX,1', 'BSWAP AX'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                i80286.assemble(source)

    def test_forward_reference(self):
        source = 'CALL target' + chr(10) + 'target: PUSHA'
        self.assertEqual(bytes.fromhex('E8 00 00 60'), i80286.assemble(source)[0])

    def test_cli(self):
        root = pathlib.Path(__file__).resolve().parents[4]
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory)
            source, output = path / 'test.asm', path / 'test.bin'
            source.write_text('PUSHA' + chr(10) + 'CLTS' + chr(10), encoding='utf-8')
            result = subprocess.run([sys.executable, str(root / 'tools/i80286/asm80286.py'),
                                     str(source), '-o', str(output)], capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertEqual(bytes.fromhex('60 0F 06'), output.read_bytes())


if __name__ == '__main__':
    unittest.main()
