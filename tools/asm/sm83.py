#!/usr/bin/env python3
"""Documented Game Boy SM83 instruction set for the shared assembler."""
from __future__ import annotations

import re
import sys

from engine import AsmError, CpuSpec, eval_expr, run_cli

FIXED = {
    'NOP': (0x00,), 'HALT': (0x76,), 'DI': (0xF3,), 'EI': (0xFB,),
    'RLCA': (0x07,), 'RRCA': (0x0F,), 'RLA': (0x17,), 'RRA': (0x1F,),
    'DAA': (0x27,), 'CPL': (0x2F,), 'SCF': (0x37,), 'CCF': (0x3F,),
    'RETI': (0xD9,),
}
REG = {name: index for index, name in enumerate(('B', 'C', 'D', 'E', 'H', 'L', '[HL]', 'A'))}
PAIR = {'BC': 0, 'DE': 1, 'HL': 2, 'SP': 3}
STACK = {'BC': 0, 'DE': 1, 'HL': 2, 'AF': 3}
COND = {'NZ': 0, 'Z': 1, 'NC': 2, 'C': 3}
ALU = {'ADD': 0x80, 'ADC': 0x88, 'SUB': 0x90, 'SBC': 0x98,
       'AND': 0xA0, 'XOR': 0xA8, 'OR': 0xB0, 'CP': 0xB8}
ROTATE = {'RLC': 0x00, 'RRC': 0x08, 'RL': 0x10, 'RR': 0x18,
          'SLA': 0x20, 'SRA': 0x28, 'SWAP': 0x30, 'SRL': 0x38}
BIT_OP = {'BIT': 0x40, 'RES': 0x80, 'SET': 0xC0}


def memory(operand: str) -> str | None:
    if operand.startswith('[') and operand.endswith(']'):
        return operand[1:-1].strip()
    return None


class SM83(CpuSpec):
    name = 'Game Boy SM83'
    word_endian = 'little'
    known_words = (set(FIXED) | set(ALU) | set(ROTATE) | set(BIT_OP) |
                   {'LD', 'LDH', 'INC', 'DEC', 'JP', 'JR', 'CALL', 'RET',
                    'RST', 'STOP', 'PUSH', 'POP'})

    def size(self, mnemonic, operand, symbols, pc):
        return len(self.encode(mnemonic, operand, symbols, pc, False))

    def emit(self, mnemonic, operand, symbols, pc, size_hint):
        return self.encode(mnemonic, operand, symbols, pc, True)

    def encode(self, mnemonic, operand, symbols, pc, strict):
        args = [arg.strip() for arg in operand.split(',')] if operand.strip() else []
        upper = [arg.upper().replace(' ', '') for arg in args]
        if not all(args):
            raise AsmError('empty operand')

        def number(expr, low, high, description):
            if not expr.strip():
                raise AsmError('missing expression')
            value = eval_expr(expr.replace('@', '*'), symbols, pc, wrap=False) if strict else 0
            if strict and not low <= value <= high:
                raise AsmError(f'{description} out of range: {value}')
            return value

        def byte(expr):
            return number(expr, -128, 255, 'byte') & 0xFF

        def word(expr):
            value = number(expr, 0, 65535, 'address or word')
            return (value & 0xFF, value >> 8)

        def signed(expr):
            return number(expr, -128, 127, 'signed byte') & 0xFF

        def relative(expr):
            target = number(expr, 0, 65535, 'branch target')
            if not strict:
                return 0
            delta = ((target - (pc + 2) + 32768) & 0xFFFF) - 32768
            if not -128 <= delta <= 127:
                raise AsmError(f'relative branch out of range: {delta}')
            return delta & 0xFF

        def high_byte(expr):
            value = number(expr, 0, 65535, 'high-memory address')
            if strict and not (0 <= value <= 255 or 0xFF00 <= value <= 0xFFFF):
                raise AsmError(f'high-memory address out of range: {value}')
            return value & 0xFF

        def fail():
            raise AsmError(f'invalid operands for {mnemonic}: {operand}')

        if mnemonic in FIXED:
            if args:
                fail()
            return bytes(FIXED[mnemonic])
        if mnemonic == 'STOP' and len(args) <= 1:
            return bytes((0x10, byte(args[0]) if args else 0))

        if mnemonic == 'LD' and len(args) == 2:
            dst, src = upper
            dm, sm = memory(args[0]), memory(args[1])
            if dst in REG and src in REG:
                if dst == src == '[HL]':
                    fail()
                return bytes((0x40 + 8 * REG[dst] + REG[src],))
            if dst == 'SP' and src == 'HL':
                return bytes((0xF9,))
            if dst == 'HL':
                match = re.fullmatch(r'SP\s*([+-].+)', args[1], re.IGNORECASE)
                if match:
                    return bytes((0xF8, signed(match[1])))
            indirect = {'BC': (0x02, 0x0A), 'DE': (0x12, 0x1A),
                        'HLI': (0x22, 0x2A), 'HL+': (0x22, 0x2A),
                        'HLD': (0x32, 0x3A), 'HL-': (0x32, 0x3A),
                        'C': (0xE2, 0xF2)}
            if dm is not None and src == 'A' and dst[1:-1] in indirect:
                return bytes((indirect[dst[1:-1]][0],))
            if sm is not None and dst == 'A' and src[1:-1] in indirect:
                return bytes((indirect[src[1:-1]][1],))
            if dm is not None and src == 'SP':
                return bytes((0x08, *word(dm)))
            if dm is not None and src == 'A':
                return bytes((0xEA, *word(dm)))
            if sm is not None and dst == 'A':
                return bytes((0xFA, *word(sm)))
            if dst in PAIR and sm is None and src not in PAIR and src not in REG:
                return bytes((0x01 + 16 * PAIR[dst], *word(args[1])))
            if dst in REG and sm is None and src not in PAIR:
                return bytes((0x06 + 8 * REG[dst], byte(args[1])))
            fail()

        if mnemonic == 'LDH' and len(args) == 2:
            dst, src = upper
            dm, sm = memory(args[0]), memory(args[1])
            if dm is not None and src == 'A':
                return bytes((0xE2,)) if dst == '[C]' else bytes((0xE0, high_byte(dm)))
            if sm is not None and dst == 'A':
                return bytes((0xF2,)) if src == '[C]' else bytes((0xF0, high_byte(sm)))
            fail()

        if mnemonic in ('INC', 'DEC') and len(args) == 1:
            reg = upper[0]
            if reg in REG:
                return bytes(((0x04 if mnemonic == 'INC' else 0x05) + 8 * REG[reg],))
            if reg in PAIR:
                return bytes(((0x03 if mnemonic == 'INC' else 0x0B) + 16 * PAIR[reg],))
            fail()

        if mnemonic in ALU:
            if len(args) == 2 and upper[0] == 'HL' and mnemonic == 'ADD' and upper[1] in PAIR:
                return bytes((0x09 + 16 * PAIR[upper[1]],))
            if len(args) == 2 and upper[0] == 'SP' and mnemonic == 'ADD':
                return bytes((0xE8, signed(args[1])))
            if len(args) == 2 and upper[0] == 'A':
                expr, reg = args[1], upper[1]
            elif len(args) == 1:
                expr, reg = args[0], upper[0]
            else:
                fail()
            if reg in REG:
                return bytes((ALU[mnemonic] + REG[reg],))
            if memory(expr) is not None or reg in PAIR:
                fail()
            return bytes((ALU[mnemonic] + 0x46, byte(expr)))

        if mnemonic in ROTATE and len(args) == 1 and upper[0] in REG:
            return bytes((0xCB, ROTATE[mnemonic] + REG[upper[0]]))
        if mnemonic in BIT_OP and len(args) == 2 and upper[1] in REG:
            bit = number(args[0], 0, 7, 'bit number')
            return bytes((0xCB, BIT_OP[mnemonic] + 8 * bit + REG[upper[1]]))

        if mnemonic == 'RET':
            if not args:
                return bytes((0xC9,))
            if len(args) == 1 and upper[0] in COND:
                return bytes((0xC0 + 8 * COND[upper[0]],))
            fail()
        if mnemonic in ('JP', 'JR', 'CALL'):
            if len(args) == 1:
                if mnemonic == 'JP' and upper[0] == 'HL':
                    return bytes((0xE9,))
                if mnemonic == 'JR':
                    return bytes((0x18, relative(args[0])))
                return bytes((0xC3 if mnemonic == 'JP' else 0xCD, *word(args[0])))
            if len(args) == 2 and upper[0] in COND:
                condition = COND[upper[0]]
                if mnemonic == 'JR':
                    return bytes((0x20 + 8 * condition, relative(args[1])))
                return bytes(((0xC2 if mnemonic == 'JP' else 0xC4) + 8 * condition, *word(args[1])))
            fail()
        if mnemonic in ('PUSH', 'POP') and len(args) == 1 and upper[0] in STACK:
            return bytes(((0xC5 if mnemonic == 'PUSH' else 0xC1) + 16 * STACK[upper[0]],))
        if mnemonic == 'RST' and len(args) == 1:
            vector = number(args[0], 0, 0x38, 'RST address')
            if vector % 8:
                fail()
            return bytes((0xC7 + vector,))
        fail()


SPEC = SM83()


def assemble(source: str, source_name: str = 'source', base_dir: str = ''):
    from engine import assemble as engine_assemble
    return engine_assemble(source, SPEC, source_name, base_dir)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
