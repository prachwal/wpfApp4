#!/usr/bin/env python3
"""Byte-level and CLI regression tests for Intel 80486."""
import pathlib
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_80486 import assembler as i80486
from engine import AsmError


class Intel80486Tests(unittest.TestCase):
    def test_encodings(self):
        examples = (
            (32, 'BSWAP EDI', '0F CF'),
            (16, 'BSWAP EAX', '66 0F C8'),
            (32, 'XADD EAX,EDX', '0F C1 D0'),
            (16, 'XADD EAX,EDX', '66 0F C1 D0'),
            (32, 'CMPXCHG BYTE [EBX],CL', '0F B0 0B'),
            (32, 'LOCK CMPXCHG DWORD [EBX+ECX*4+8],EAX', 'F0 0F B1 44 8B 08'),
            (32, 'INVD', '0F 08'),
            (32, 'WBINVD', '0F 09'),
            (32, 'INVLPG [EAX]', '0F 01 38'),
            (16, 'INVLPG [EBX]', '67 0F 01 3B'),
            (32, 'MOV EAX,12345678H', 'B8 78 56 34 12'),
        )
        for bits, source, expected in examples:
            with self.subTest(bits=bits, source=source):
                self.assertEqual(bytes.fromhex(expected), i80486.assemble(source, bits=bits)[0])

    def test_invalid_operands(self):
        for source in ('BSWAP AX', 'BSWAP [EAX]', 'XADD AX,EBX',
                       'CMPXCHG [EAX],1', 'INVLPG EAX', 'INVD EAX',
                       'CPUID', 'RDTSC', 'CMPXCHG8B [EAX]'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                i80486.assemble(source)

    def test_labels(self):
        source = chr(10).join(('JZ NEAR done', 'BSWAP EAX', 'done: RET'))
        self.assertEqual(bytes.fromhex('0F 84 02 00 00 00 0F C8 C3'), i80486.assemble(source)[0])

    def test_short_branch_boundaries(self):
        for bits in (16, 32):
            for branch in ('JMP SHORT', 'JZ SHORT', 'LOOP'):
                for padding, valid in ((127, True), (128, False)):
                    source = chr(10).join((f'{branch} target', f'DS {padding}', 'target: NOP'))
                    with self.subTest(bits=bits, branch=branch, padding=padding):
                        if valid:
                            self.assertEqual(0x7F, i80486.assemble(source, bits=bits)[0][1])
                        else:
                            with self.assertRaises(AsmError):
                                i80486.assemble(source, bits=bits)
                for padding, valid in ((125, True), (126, False)):
                    source = chr(10).join(('target: NOP', f'DS {padding}', f'{branch} target'))
                    with self.subTest(bits=bits, branch=branch, padding=padding):
                        if valid:
                            self.assertEqual(0x80, i80486.assemble(source, bits=bits)[0][-1])
                        else:
                            with self.assertRaises(AsmError):
                                i80486.assemble(source, bits=bits)

    def test_address_displacement_boundaries(self):
        examples = (
            ('MOV EDX,[EAX+ECX*8+127]', '8B 54 C8 7F'),
            ('MOV EDX,[EAX+ECX*8+128]', '8B 94 C8 80 00 00 00'),
            ('MOV EDX,[EBP+ECX*4-128]', '8B 54 8D 80'),
            ('MOV EDX,[EBP+ECX*4-129]', '8B 94 8D 7F FF FF FF'),
            ('MOV EDX,[ESP]', '8B 14 24'),
            ('MOV EDX,[EAX+ESP]', '8B 14 04'),
            ('MOV EDX,[ECX*8]', '8B 14 CD 00 00 00 00'),
            ('MOV EDX,[EAX+0FFFFFFFFH]', '8B 50 FF'),
            ('MOV EDX,[EAX+80000000H]', '8B 90 00 00 00 80'),
        )
        for source, expected in examples:
            with self.subTest(source=source):
                self.assertEqual(bytes.fromhex(expected), i80486.assemble(source)[0])
        for source in ('MOV EDX,[EAX+ESP*2]', 'MOV EDX,[EAX+ECX*3]',
                       'MOV EDX,[EAX+BX]', 'MOV EDX,[EAX+ECX+EDX]',
                       'MOV EDX,[EAX-ECX]', 'MOV EDX,[ESP+ESP]'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                i80486.assemble(source)

    def test_lock(self):
        for source in ('LOCK BSWAP EAX', 'LOCK XADD EAX,EBX', 'LOCK INVD',
                       'LOCK CMPXCHG EAX,EBX', 'LOCK BT DWORD [EAX],1',
                       'LOCK MOV [EAX],EBX', 'LOCK INVLPG [EAX]',
                       'LOCK', 'LOCK REP MOVSB'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                i80486.assemble(source)
        examples = (
            ('LOCK XADD DWORD [EAX],EBX', 'F0 0F C1 18'),
            ('LOCK XCHG EAX,[EBX]', 'F0 87 03'),
            ('LOCK XCHG [EBX],EAX', 'F0 87 03'),
            ('LOCK BTS DWORD [EAX],1', 'F0 0F BA 28 01'),
            ('LOCK ADD DWORD [EAX],1', 'F0 83 00 01'),
            ('LOCK ADD WORD FS:[EBX],1', '64 F0 66 83 03 01'),
        )
        for source, expected in examples:
            with self.subTest(source=source):
                self.assertEqual(bytes.fromhex(expected), i80486.assemble(source)[0])

    def test_cli(self):
        root = pathlib.Path(__file__).resolve().parents[4]
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory)
            source, output = path / 'test.asm', path / 'test.bin'
            source.write_text('BSWAP EAX' + chr(10), encoding='utf-8')
            for bits, expected in ((16, '66 0F C8'), (32, '0F C8')):
                with self.subTest(bits=bits):
                    result = subprocess.run([sys.executable, str(root / 'tools/i80486/asm80486.py'),
                                             '--bits', str(bits), str(source), '-o', str(output)],
                                            capture_output=True, text=True)
                    self.assertEqual(0, result.returncode, result.stderr)
                    self.assertEqual(bytes.fromhex(expected), output.read_bytes())


if __name__ == '__main__':
    unittest.main()
