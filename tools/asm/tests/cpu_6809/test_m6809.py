#!/usr/bin/env python3
"""Byte-level and CLI regression tests for the Motorola 6809 assembler."""
import pathlib
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_6809 import assembler as m6809
from engine import AsmError


class M6809Tests(unittest.TestCase):
    def test_indexed_postbytes(self):
        for register, base in (('X', 0), ('Y', 0x20), ('U', 0x40), ('S', 0x60)):
            for operand, post in (
                (f',{register}', [0x84]), (f',{register}+', [0x80]),
                (f',{register}++', [0x81]), (f',-{register}', [0x82]),
                (f',--{register}', [0x83]), (f'A,{register}', [0x86]),
                (f'B,{register}', [0x85]), (f'D,{register}', [0x8B]),
                (f'[,{register}]', [0x94]),
                (f'[,{register}++]', [0x91]),
                (f'<127,{register}', [0x88, 0x7F]),
                (f'>1,{register}', [0x89, 0, 1]),
                (f'[-1,{register}]', [0x98, 0xFF]),
                (f'[-129,{register}]', [0x99, 0xFF, 0x7F]),
                (f'-16,{register}', [0x10]), (f'15,{register}', [0x0F]),
                (f'-17,{register}', [0x88, 0xEF]),
                (f'128,{register}', [0x89, 0, 0x80]),
            ):
                with self.subTest(operand=operand):
                    expected = bytes([0xA6, post[0] | base, *post[1:]])
                    self.assertEqual(expected, m6809.assemble(f'LDA {operand}')[0])

    def test_unary_and_branch_opcode_pages(self):
        unary = {'NEG': 0x0, 'COM': 0x3, 'LSR': 0x4, 'ROR': 0x6,
                 'ASR': 0x7, 'ASL': 0x8, 'ROL': 0x9, 'DEC': 0xA,
                 'INC': 0xC, 'TST': 0xD, 'JMP': 0xE, 'CLR': 0xF}
        for mnemonic, low in unary.items():
            for operand, high, tail in (('<$42', 0x00, '42'), (',X', 0x60, '84'),
                                        ('>$1234', 0x70, '12 34')):
                with self.subTest(mnemonic=mnemonic, operand=operand):
                    self.assertEqual(bytes.fromhex(f'{high + low:02X} {tail}'),
                                     m6809.assemble(f'{mnemonic} {operand}')[0])
            if mnemonic != 'JMP':
                for register, high in (('A', 0x40), ('B', 0x50)):
                    with self.subTest(mnemonic=mnemonic, register=register):
                        self.assertEqual(bytes([high + low]),
                                         m6809.assemble(mnemonic + register)[0])
        conditions = ('RA', 'RN', 'HI', 'LS', 'CC', 'CS', 'NE', 'EQ',
                      'VC', 'VS', 'PL', 'MI', 'GE', 'LT', 'GT', 'LE')
        for index, condition in enumerate(conditions):
            with self.subTest(condition=condition):
                self.assertEqual(bytes([0x20 + index, 0xFE]),
                                 m6809.assemble(f'B{condition} $0000')[0])
                if index:
                    self.assertEqual(bytes([0x10, 0x20 + index, 0xFF, 0xFC]),
                                     m6809.assemble(f'LB{condition} $0000')[0])

    def test_memory_opcode_pages(self):
        # Motorola opcode map. Each row gives the immediate opcode, or the
        # direct opcode for instructions without an immediate form.
        rows = [
            ('SUBA', '', 0x80, 8), ('CMPA', '', 0x81, 8),
            ('SBCA', '', 0x82, 8), ('SUBD', '', 0x83, 16),
            ('ANDA', '', 0x84, 8), ('BITA', '', 0x85, 8),
            ('LDA', '', 0x86, 8), ('EORA', '', 0x88, 8),
            ('ADCA', '', 0x89, 8), ('ORA', '', 0x8A, 8),
            ('ADDA', '', 0x8B, 8), ('CMPX', '', 0x8C, 16),
            ('LDX', '', 0x8E, 16), ('SUBB', '', 0xC0, 8),
            ('CMPB', '', 0xC1, 8), ('SBCB', '', 0xC2, 8),
            ('ADDD', '', 0xC3, 16), ('ANDB', '', 0xC4, 8),
            ('BITB', '', 0xC5, 8), ('LDB', '', 0xC6, 8),
            ('EORB', '', 0xC8, 8), ('ADCB', '', 0xC9, 8),
            ('ORB', '', 0xCA, 8), ('ADDB', '', 0xCB, 8),
            ('LDD', '', 0xCC, 16), ('LDU', '', 0xCE, 16),
            ('CMPD', '10', 0x83, 16), ('CMPY', '10', 0x8C, 16),
            ('LDY', '10', 0x8E, 16), ('LDS', '10', 0xCE, 16),
            ('CMPU', '11', 0x83, 16), ('CMPS', '11', 0x8C, 16),
        ]
        for mnemonic, prefix, opcode, width in rows:
            immediate = ('42', '12 34')[width == 16]
            for operand, op, tail in (
                ('#' + ('$42' if width == 8 else '$1234'), opcode, immediate),
                ('<$42', opcode + 0x10, '42'),
                (',X', opcode + 0x20, '84'),
                ('>$1234', opcode + 0x30, '12 34'),
            ):
                with self.subTest(mnemonic=mnemonic, operand=operand):
                    expected = bytes.fromhex(f'{prefix} {op:02X} {tail}')
                    self.assertEqual(expected, m6809.assemble(f'{mnemonic} {operand}')[0])

        stores = [('STA', '', 0x97), ('STB', '', 0xD7), ('STD', '', 0xDD),
                  ('STX', '', 0x9F), ('STU', '', 0xDF), ('JSR', '', 0x9D),
                  ('STY', '10', 0x9F), ('STS', '10', 0xDF)]
        for mnemonic, prefix, opcode in stores:
            for operand, delta, tail in (('<$42', 0, '42'), (',X', 0x10, '84'),
                                         ('>$1234', 0x20, '12 34')):
                with self.subTest(mnemonic=mnemonic, operand=operand):
                    expected = bytes.fromhex(f'{prefix} {opcode + delta:02X} {tail}')
                    self.assertEqual(expected, m6809.assemble(f'{mnemonic} {operand}')[0])

    def test_encodings(self):
        cases = {
            'NOP': '12',
            'RTS': '39',
            'SWI2': '10 3F',
            'SWI3': '11 3F',
            'LDA #$42': '86 42',
            'LDA #-1': '86 FF',
            'LDA #-128': '86 80',
            'LDD #$1234': 'CC 12 34',
            'LDY #$1234': '10 8E 12 34',
            'LDS #$1234': '10 CE 12 34',
            'CMPU #$1234': '11 83 12 34',
            'CMPS #$1234': '11 8C 12 34',
            'LDA <$42': '96 42',
            'LDA >$1234': 'B6 12 34',
            'STA >$1234': 'B7 12 34',
            'STS >$1234': '10 FF 12 34',
            'JMP <$42': '0E 42',
            'JMP >$1234': '7E 12 34',
            'LDA ,X': 'A6 84',
            'LDA 0,X': 'A6 84',
            'LDA ,X+': 'A6 80',
            'LDA ,X++': 'A6 81',
            'LDA ,-Y': 'A6 A2',
            'LDA ,--U': 'A6 C3',
            'LDA A,S': 'A6 E6',
            'LDA B,X': 'A6 85',
            'LDA D,Y': 'A6 AB',
            'LDA 15,X': 'A6 0F',
            'LDA -16,X': 'A6 10',
            'LDA 16,X': 'A6 88 10',
            'LDA -129,X': 'A6 89 FF 7F',
            'LDA [,X]': 'A6 94',
            'LDA [5,X]': 'A6 98 05',
            'LDA [$1234]': 'A6 9F 12 34',
            'TFR X,Y': '1F 12',
            'TFR A,B': '1F 89',
            'EXG D,X': '1E 01',
            'PSHS A,B,PC': '34 86',
            'PULU S,DP,CC': '37 49',
            'PSHU S': '36 40',
            'BRA $0004': '20 02',
            'LBRA $0004': '16 00 01',
            'LBNE $0005': '10 26 00 01',
            'BSR $0000': '8D FE',
        }
        for source, expected in cases.items():
            with self.subTest(source=source):
                self.assertEqual(bytes.fromhex(expected), m6809.assemble(source)[0])

    def test_forward_references(self):
        cases = {
            'LDA #LO(target)\nBRA target\ntarget: NOP': '86 04 20 00 12',
            'LDA <target,PCR\nNOP\ntarget: NOP': 'A6 8C 01 12 12',
            'LDY <target,PCR\nNOP\ntarget: NOP': '10 AE 8C 01 12 12',
            'LDA >target,PCR\nNOP\ntarget: NOP': 'A6 8D 00 01 12 12',
            'LDA [target,PCR]\nNOP\ntarget: NOP': 'A6 9D 00 01 12 12',
            'start: NOP\nLDA <start,PCR': '12 A6 8C FC',
            'start: NOP\nLDY >start,PCR': '12 10 AE 8D FF FA',
        }
        for source, expected in cases.items():
            with self.subTest(source=source):
                self.assertEqual(bytes.fromhex(expected), m6809.assemble(source)[0])

    def test_branch_boundaries(self):
        self.assertEqual(bytes.fromhex('20 7F') + bytes(127) + bytes.fromhex('12'),
                         m6809.assemble('BRA target\nDS 127\ntarget: NOP')[0])
        self.assertEqual(bytes.fromhex('12') + bytes(125) + bytes.fromhex('20 80'),
                         m6809.assemble('start: NOP\nDS 125\nBRA start')[0])
        with self.assertRaises(AsmError):
            m6809.assemble('BRA target\nDS 128\ntarget: NOP')

    def test_invalid_operands(self):
        for source in ('LDA #missing', 'STA #1', 'TFR A,X', 'PSHS S',
                       'LDA [,X+]', 'BRA $0200', 'NOP 1', 'LDA <128,X',
                       'LDA #$100', 'LDA #-129', 'LDA <$100'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                m6809.assemble(source)

    def test_cli(self):
        root = pathlib.Path(__file__).resolve().parents[4]
        cli = root / 'tools' / 'm6809' / 'asm6809.py'
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory)
            source = path / 'test.a09'
            source.write_text('ORG $0010\nstart: LDA #$42\nRTS\n', encoding='utf-8')
            output, listing, symbols = (path / name for name in ('out.bin', 'out.lst', 'out.sym'))
            result = subprocess.run([sys.executable, str(cli), str(source), '-o', str(output),
                                     '--listing', str(listing), '--symbols', str(symbols)],
                                    capture_output=True, text=True, cwd=directory)
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertEqual(bytes(16) + bytes.fromhex('86 42 39'), output.read_bytes())
            self.assertIn('LDA', listing.read_text(encoding='utf-8'))
            self.assertIn('start = $0010', symbols.read_text(encoding='utf-8'))
            result = subprocess.run([sys.executable, str(cli), str(source), '-o', str(output),
                                     '--format', 'hex'], capture_output=True, text=True, cwd=directory)
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertIn(':03001000864239', output.read_text(encoding='utf-8'))
            self.assertEqual(':00000001FF', output.read_text(encoding='utf-8').splitlines()[-1])
            source.write_text('STA #1', encoding='utf-8')
            result = subprocess.run([sys.executable, str(cli), str(source), '-o', str(output)],
                                    capture_output=True, text=True, cwd=directory)
            self.assertNotEqual(0, result.returncode)
            self.assertNotIn('Traceback', result.stderr)


if __name__ == '__main__':
    unittest.main()
