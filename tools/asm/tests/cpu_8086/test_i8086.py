#!/usr/bin/env python3
"""Byte-level and CLI regression tests for Intel 8086."""
import pathlib
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_8086 import assembler as i8086
from engine import AsmError


class Intel8086Tests(unittest.TestCase):
    def test_encodings(self):
        examples = {
            'NOP': '90', 'HLT': 'F4', 'IRET': 'CF', 'PUSHF': '9C',
            'MOV AX,1234H': 'B8 34 12', 'MOV AL,42H': 'B0 42',
            'MOV AX,[BX+SI]': '8B 00', 'MOV DX,[BP+DI-128]': '8B 53 80',
            'MOV AX,[BP]': '8B 46 00', 'MOV WORD [BX+SI+128],1234H': 'C7 80 80 00 34 12',
            'LEA SI,[BP+DI+16]': '8D 73 10', 'MOV AX,ES:[BX]': '26 8B 07',
            'PUSH DS': '1E', 'POP ES': '07', 'INT 21H': 'CD 21',
            'SHL AX,1': 'D1 E0', 'SHR BYTE [BX],CL': 'D2 2F',
            'REP MOVSB': 'F3 A4', 'RET 4': 'C2 04 00',
            'RETF 4': 'CA 04 00', 'TEST AX,[BX]': '85 07',
            'MOV AX,[BX+65535]': '8B 47 FF', 'MOV AX,[-1+BX]': '8B 47 FF',
        }
        for source, expected in examples.items():
            with self.subTest(source=source):
                self.assertEqual(bytes.fromhex(expected), i8086.assemble(source)[0])

    def test_branches(self):
        for source, expected in (
            ('start: NOP\nJNZ start', '90 75 FD'),
            ('JZ target\nNOP\ntarget: HLT', '74 01 90 F4'),
            ('JMP SHORT 129', 'EB 7F'),
            ('ORG 256\nLOOP 130', 'E2 80'),
        ):
            with self.subTest(source=source):
                self.assertTrue(i8086.assemble(source)[0].endswith(bytes.fromhex(expected)))

    def test_forward_address(self):
        source = 'MOV AX,[BX+target]' + chr(10) + 'target: NOP'
        self.assertEqual(bytes.fromhex('8B 87 04 00 90'), i8086.assemble(source)[0])

    def test_invalid_operands(self):
        for source in ('PUSHA', 'MOV EAX,1', 'MOV [BX],[SI]', 'MOV CS,AX',
                       'MOV BYTE [BX],256', 'SHL AX,2', 'PUSH 1', 'JZ 130',
                       'MOV AX,[AX]', 'MOV [BX],1', 'INT 256', 'RET [1]', 'AAM [42]'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                i8086.assemble(source)

    def test_cli(self):
        root = pathlib.Path(__file__).resolve().parents[4]
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory)
            source, output = path / 'test.asm', path / 'test.bin'
            source.write_text('MOV AX,1234H\nHLT\n', encoding='utf-8')
            result = subprocess.run([sys.executable, str(root / 'tools/i8086/asm8086.py'),
                                     str(source), '-o', str(output)], capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertEqual(bytes.fromhex('B8 34 12 F4'), output.read_bytes())


if __name__ == '__main__':
    unittest.main()
