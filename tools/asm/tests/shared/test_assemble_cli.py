#!/usr/bin/env python3
"""Verify the common assembler entry point for every processor."""
import pathlib
import subprocess
import sys
import tempfile
import unittest

CLI = pathlib.Path(__file__).resolve().parents[2] / 'assemble.py'


class AssembleCliTests(unittest.TestCase):
    def test_processors(self):
        expected = {
            '1802': 'c4', '6502': 'ea', '8080': '00', '8085': '00',
            '8086': '90', '80286': '90', '80386': '90', '80486': '90',
            '68000': '4e71', '6809': '12', 'sm83': '00', 'z80': '00',
        }
        with tempfile.TemporaryDirectory() as directory:
            source = pathlib.Path(directory) / 'test.asm'
            output = pathlib.Path(directory) / 'test.bin'
            source.write_text('NOP\n', encoding='utf-8')
            for cpu, code in expected.items():
                with self.subTest(cpu=cpu):
                    result = subprocess.run([sys.executable, str(CLI), cpu, str(source),
                                             '-o', str(output)], capture_output=True, text=True)
                    self.assertEqual(0, result.returncode, result.stderr)
                    self.assertEqual(bytes.fromhex(code), output.read_bytes())

    def test_options(self):
        result = subprocess.run([sys.executable, str(CLI), '68000', '--bits', '16'],
                                capture_output=True, text=True)
        self.assertNotEqual(0, result.returncode)
        self.assertIn('--bits applies only', result.stderr)
        result = subprocess.run([sys.executable, str(CLI), '80386', '--help'],
                                capture_output=True, text=True)
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertIn('--fpu', result.stdout)


if __name__ == '__main__':
    unittest.main()
