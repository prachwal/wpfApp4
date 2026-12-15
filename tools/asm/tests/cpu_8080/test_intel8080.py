#!/usr/bin/env python3
"""Intel 8080/8085 opcode and CLI regression tests."""
import pathlib
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from assemblers.cpu_8080 import assembler as i8080
from assemblers.cpu_8085 import assembler as i8085
from engine import AsmError


def vectors():
    # Intel opcode fields, including the memory register M.
    registers = 'B C D E H L M A'.split()
    for dst, d in enumerate(registers):
        yield f'MVI {d},$42', bytes([0x06 + 8 * dst, 0x42])
        yield f'INR {d}', bytes([0x04 + 8 * dst])
        yield f'DCR {d}', bytes([0x05 + 8 * dst])
        for src, s in enumerate(registers):
            if d == s == 'M':
                continue  # 76 is HLT
            yield f'MOV {d},{s}', bytes([0x40 + 8 * dst + src])
    for base, mnemonic in zip(range(0x80, 0xC0, 8),
                              'ADD ADC SUB SBB ANA XRA ORA CMP'.split()):
        for index, register in enumerate(registers):
            yield f'{mnemonic} {register}', bytes([base + index])
    for index, pair in enumerate(('B', 'D', 'H', 'SP')):
        yield f'LXI {pair},$1234', bytes([0x01 + 16 * index, 0x34, 0x12])
        for mnemonic, base in (('INX', 0x03), ('DCX', 0x0B), ('DAD', 0x09)):
            yield f'{mnemonic} {pair}', bytes([base + 16 * index])
    for index, pair in enumerate(('B', 'D', 'H', 'PSW')):
        yield f'PUSH {pair}', bytes([0xC5 + 16 * index])
        yield f'POP {pair}', bytes([0xC1 + 16 * index])
    for index, condition in enumerate(('NZ', 'Z', 'NC', 'C', 'PO', 'PE', 'P', 'M')):
        yield f'R{condition}', bytes([0xC0 + 8 * index])
        yield f'J{condition} $1234', bytes([0xC2 + 8 * index, 0x34, 0x12])
        yield f'C{condition} $1234', bytes([0xC4 + 8 * index, 0x34, 0x12])
        yield f'RST {index}', bytes([0xC7 + 8 * index])
    for mnemonic, opcode in zip('ADI ACI SUI SBI ANI XRI ORI CPI'.split(), range(0xC6, 0x100, 8)):
        yield f'{mnemonic} $42', bytes([opcode, 0x42])
    for source, expected in {
        'STAX B': '02', 'STAX D': '12', 'LDAX B': '0A', 'LDAX D': '1A',
        'RLC': '07', 'RRC': '0F', 'RAL': '17', 'RAR': '1F',
        'DAA': '27', 'CMA': '2F', 'STC': '37', 'CMC': '3F',
        'SHLD $1234': '22 34 12', 'LHLD $1234': '2A 34 12',
        'STA $1234': '32 34 12', 'LDA $1234': '3A 34 12',
        'NOP': '00', 'HLT': '76', 'JMP $1234': 'C3 34 12',
        'RET': 'C9', 'CALL $1234': 'CD 34 12', 'OUT $42': 'D3 42',
        'IN $42': 'DB 42', 'XTHL': 'E3', 'PCHL': 'E9', 'XCHG': 'EB',
        'SPHL': 'F9', 'DI': 'F3', 'EI': 'FB',
    }.items():
        yield source, bytes.fromhex(expected)


class IntelAssemblerTests(unittest.TestCase):
    def test_opcode_coverage(self):
        opcodes = [encoded[0] for _, encoded in vectors()]
        undocumented = {0x08, 0x10, 0x18, 0x20, 0x28, 0x30, 0x38,
                        0xCB, 0xD9, 0xDD, 0xED, 0xFD}
        self.assertEqual(len(opcodes), len(set(opcodes)))
        self.assertEqual(set(range(256)) - undocumented, set(opcodes))
        self.assertEqual(set(range(256)) - undocumented | {0x20, 0x30},
                         {i8085.assemble(source)[0][0] for source, _ in vectors()} |
                         {i8085.assemble('RIM')[0][0], i8085.assemble('SIM')[0][0]})

    def test_documented_opcodes(self):
        for source, expected in vectors():
            for cpu in (i8080, i8085):
                with self.subTest(cpu=cpu.__name__, source=source):
                    self.assertEqual(expected, cpu.assemble(source)[0])

    def test_8085_extensions(self):
        for source, expected in (('RIM', b'\x20'), ('SIM', b'\x30')):
            with self.subTest(source=source):
                self.assertEqual(expected, i8085.assemble(source)[0])
                with self.assertRaises(AsmError):
                    i8080.assemble(source)

    def test_invalid_operands(self):
        for cpu in (i8080, i8085):
            for source in ('MOV M,M', 'LXI A,$1234', 'STAX H', 'LDAX SP',
                           'PUSH SP', 'POP A', 'RST 8', 'NOP 1', 'MVI A',
                           'JMP missing', 'MOV A,Z'):
                with self.subTest(cpu=cpu.__name__, source=source), self.assertRaises(AsmError):
                    cpu.assemble(source)

    def test_forward_labels(self):
        source = 'LXI H,table\nJMP done\ntable: DW $1234\ndone: HLT'
        for cpu in (i8080, i8085):
            self.assertEqual(bytes.fromhex('21 06 00 C3 08 00 34 12 76'), cpu.assemble(source)[0])

    def test_numeric_boundaries(self):
        for cpu in (i8080, i8085):
            for source, expected in (('MVI A,-128', '3E 80'), ('MVI A,255', '3E FF'),
                                     ('LXI H,65535', '21 FF FF'), ('RST 7', 'FF')):
                with self.subTest(cpu=cpu.__name__, source=source):
                    self.assertEqual(bytes.fromhex(expected), cpu.assemble(source)[0])
            for source in ('MVI A,-129', 'MVI A,256', 'MVI A,65536',
                           'LXI H,65536', 'JMP -32769', 'RST 65536'):
                with self.subTest(cpu=cpu.__name__, source=source), self.assertRaises(AsmError):
                    cpu.assemble(source)

    def test_intel_number_suffixes(self):
        source = 'MVI A,0FFH\nLXI H,1234H\nADI 10101010B\nOUT 77Q\nIN 42D'
        for cpu in (i8080, i8085):
            self.assertEqual(bytes.fromhex('3E FF 21 34 12 C6 AA D3 3F DB 2A'),
                             cpu.assemble(source)[0])

    def test_cli(self):
        root = pathlib.Path(__file__).resolve().parents[4]
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory)
            source, output = path / 'test.asm', path / 'test.bin'
            source.write_text('MVI A,$42\nHLT\n', encoding='utf-8')
            for model in ('8080', '8085'):
                cli = root / 'tools' / ('i' + model) / ('asm' + model + '.py')
                result = subprocess.run([sys.executable, str(cli), str(source), '-o', str(output)],
                                        capture_output=True, text=True, cwd=directory)
                self.assertEqual(0, result.returncode, result.stderr)
                self.assertEqual(bytes.fromhex('3E 42 76'), output.read_bytes())


if __name__ == '__main__':
    unittest.main()
