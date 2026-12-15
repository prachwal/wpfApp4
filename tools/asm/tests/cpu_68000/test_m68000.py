#!/usr/bin/env python3
"""MC68000 byte and error regression tests."""
import unittest
import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[2]))
from assemblers.cpu_68000 import assembler as m68000
from engine import AsmError


class M68000Tests(unittest.TestCase):
    def test_encodings(self):
        cases = {
            'MOVE.L #$12345678,D0': '203c12345678',
            'MOVE.W 4(A0,D1.L),D2': '34301804',
            'MOVE.L D0,-(A7)': '2f00',
            'MOVEM.L D0-D3/A0-A2,-(A7)': '48e7f0e0',
            'MOVEQ #-128,D7': '7e80',
            'CMPM.W (A0)+,(A1)+': 'b348',
            'ADD.L #1,D0': '068000000001',
            'MOVE.B #-128,D3': '163cff80',
            'MOVE.W $FFFF8000.W,D0': '30388000',
            'MOVE.W $FFFFFFFF.W,D0': '3038ffff',
            'MOVE.W -128(A0,D0.W),D0': '30300080',
            'MOVE.W 127(A0,D0.W),D0': '3030007f',
            'BRA.W 32769': '60007fff',
            'BRA.W -32766': '60008000',
            'BRA.S -126': '6080',
            'BRA.S 129': '607f',
            'BRA.S 1': '60ff',
            'BRA.S target\nNOP\ntarget: RTS': '60024e714e75',
            'DBRA D0,target\nNOP\ntarget: RTS': '51c800044e714e75',
            'MOVE.W target(PC),D0\nNOP\ntarget: RTS': '303a00044e714e75',
        }
        for source, expected in cases.items():
            with self.subTest(source=source):
                self.assertEqual(m68000.assemble(source)[0], bytes.fromhex(expected))

    def test_invalid(self):
        for source in ('MOVE.B A0,D0', 'MOVE.W D0,#1', 'MOVEQ #128,D0',
                       'ADDQ #0,D0', 'BRA.S target\ntarget: NOP',
                       'MOVE.W 128(A0,D0.W),D0', 'JMP D0', 'MOVE.L #1,A0,A1',
                       'MOVEM.W D0,(A0)+', 'EXTB.L D0', 'MOVE.W (A0,D0.L*2),D0',
                       'MOVE.W $8000.W,D0', 'MOVE.W $FFFF.W,D0',
                       'MOVE.W -129(A0,D0.W),D0', 'MOVE.W 128(A0,D0.W),D0',
                       'MOVE.W 32768(A0),D0', 'MOVE.W -32769(A0),D0',
                       'BRA.S 130', 'BRA.S -127', 'BRA.W 32770', 'BRA.W -32767',
                       'MOVEQ #-129,D0', 'TRAP #16', 'ADDQ #9,D0',
                       'ASL #0,D0', 'BSET #256,D0'):
            with self.subTest(source=source), self.assertRaises(AsmError):
                m68000.assemble(source)


if __name__ == '__main__':
    unittest.main()
