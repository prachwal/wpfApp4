#!/usr/bin/env python3
"""Documented Zilog Z80 instruction set for the shared assembler."""
from __future__ import annotations

import re
import sys

from engine import AsmError, CpuSpec, eval_expr, run_cli

FIXED = {
    'NOP': (0x00,), 'HALT': (0x76,), 'DI': (0xF3,), 'EI': (0xFB,),
    'EXX': (0xD9,), 'DAA': (0x27,), 'CPL': (0x2F,), 'SCF': (0x37,),
    'CCF': (0x3F,), 'RLCA': (0x07,), 'RRCA': (0x0F,), 'RLA': (0x17,),
    'RRA': (0x1F,), 'NEG': (0xED, 0x44), 'RETN': (0xED, 0x45),
    'RETI': (0xED, 0x4D), 'RRD': (0xED, 0x67), 'RLD': (0xED, 0x6F),
}
for name, opcode in {
    'LDI': 0xA0, 'LDIR': 0xB0, 'LDD': 0xA8, 'LDDR': 0xB8,
    'CPI': 0xA1, 'CPIR': 0xB1, 'CPD': 0xA9, 'CPDR': 0xB9,
    'INI': 0xA2, 'INIR': 0xB2, 'IND': 0xAA, 'INDR': 0xBA,
    'OUTI': 0xA3, 'OTIR': 0xB3, 'OUTD': 0xAB, 'OTDR': 0xBB,
}.items():
    FIXED[name] = (0xED, opcode)

REG = {name: index for index, name in enumerate(('B', 'C', 'D', 'E', 'H', 'L', '(HL)', 'A'))}
PAIR = {'BC': 0, 'DE': 1, 'HL': 2, 'SP': 3}
STACK = {'BC': 0, 'DE': 1, 'HL': 2, 'AF': 3}
INDEX = {'IX': 0xDD, 'IY': 0xFD}
COND = {name: index for index, name in enumerate(('NZ', 'Z', 'NC', 'C', 'PO', 'PE', 'P', 'M'))}
ALU = {'ADD': 0x80, 'ADC': 0x88, 'SUB': 0x90, 'SBC': 0x98,
       'AND': 0xA0, 'XOR': 0xA8, 'OR': 0xB0, 'CP': 0xB8}
ROTATE = {'RLC': 0x00, 'RRC': 0x08, 'RL': 0x10, 'RR': 0x18,
          'SLA': 0x20, 'SRA': 0x28, 'SRL': 0x38}
BIT_OP = {'BIT': 0x40, 'RES': 0x80, 'SET': 0xC0}


def parts(operand: str) -> list[str]:
    """Split operands at commas outside parentheses."""
    if not operand.strip():
        return []
    result, start, depth = [], 0, 0
    for index, char in enumerate(operand):
        if char == '(':
            depth += 1
        elif char == ')':
            depth -= 1
            if depth < 0:
                raise AsmError('unmatched parenthesis')
        elif char == ',' and depth == 0:
            result.append(operand[start:index].strip())
            start = index + 1
    result.append(operand[start:].strip())
    if depth or not all(result):
        raise AsmError('invalid operands')
    return result


def indirect(operand: str) -> str | None:
    if operand.startswith('(') and operand.endswith(')'):
        return operand[1:-1].strip()
    return None


def indexed(operand: str) -> tuple[int, str] | None:
    inner = indirect(operand)
    if inner is None:
        return None
    match = re.fullmatch(r'(IX|IY)\s*([+-].+)?', inner, re.IGNORECASE)
    if match:
        return INDEX[match[1].upper()], match[2] or '0'
    return None


class Z80(CpuSpec):
    name = 'Zilog Z80'
    word_endian = 'little'
    known_words = (set(FIXED) | set(ALU) | set(ROTATE) | set(BIT_OP) |
                   {'LD', 'INC', 'DEC', 'JP', 'JR', 'DJNZ', 'CALL', 'RET',
                    'RST', 'IM', 'EX', 'IN', 'OUT', 'PUSH', 'POP'})

    def size(self, mnemonic, operand, symbols, pc):
        return len(self.encode(mnemonic, operand, symbols, pc, False))

    def emit(self, mnemonic, operand, symbols, pc, size_hint):
        return self.encode(mnemonic, operand, symbols, pc, True)

    def encode(self, mnemonic, operand, symbols, pc, strict):
        args = parts(operand)
        upper = [arg.upper().replace(' ', '') for arg in args]

        def number(expr, low, high, description):
            if not expr.strip():
                raise AsmError('missing expression')
            value = eval_expr(expr, symbols, pc, wrap=False) if strict else 0
            if strict and not low <= value <= high:
                raise AsmError(f'{description} out of range: {value}')
            return value

        def byte(expr):
            return number(expr, -128, 255, 'byte') & 0xFF

        def word(expr):
            value = number(expr, -32768, 65535, 'word') & 0xFFFF
            return (value & 0xFF, value >> 8)

        def displacement(expr):
            return number(expr, -128, 127, 'index displacement') & 0xFF

        def relative(expr):
            target = number(expr, 0, 65535, 'branch target')
            if not strict:
                return 0
            delta = ((target - (pc + 2) + 32768) & 0xFFFF) - 32768
            if not -128 <= delta <= 127:
                raise AsmError(f'relative branch out of range: {delta}')
            return delta & 0xFF

        def fail():
            raise AsmError(f'invalid operands for {mnemonic}: {operand}')

        if mnemonic in FIXED:
            if args:
                fail()
            return bytes(FIXED[mnemonic])

        if mnemonic == 'LD' and len(args) == 2:
            dst, src = upper
            di, si = indexed(args[0]), indexed(args[1])
            dm, sm = indirect(args[0]), indirect(args[1])
            if dst == 'SP' and src in ('HL', 'IX', 'IY'):
                return bytes(([INDEX[src]] if src in INDEX else []) + [0xF9])
            special = {('A', 'I'): 0x57, ('A', 'R'): 0x5F,
                       ('I', 'A'): 0x47, ('R', 'A'): 0x4F}
            if (dst, src) in special:
                return bytes((0xED, special[dst, src]))
            if di and src in REG and src != '(HL)':
                prefix, offset = di
                return bytes((prefix, 0x70 + REG[src], displacement(offset)))
            if si and dst in REG and dst != '(HL)':
                prefix, offset = si
                return bytes((prefix, 0x46 + 8 * REG[dst], displacement(offset)))
            if di and not si and sm is None and src not in REG and src not in PAIR and src not in INDEX:
                prefix, offset = di
                return bytes((prefix, 0x36, displacement(offset), byte(args[1])))
            if dst in REG and src in REG:
                if dst == src == '(HL)':
                    fail()
                return bytes((0x40 + 8 * REG[dst] + REG[src],))
            if dst == 'A' and src in ('(BC)', '(DE)'):
                return bytes((0x0A if src == '(BC)' else 0x1A,))
            if src == 'A' and dst in ('(BC)', '(DE)'):
                return bytes((0x02 if dst == '(BC)' else 0x12,))
            if sm is not None and src != '(HL)' and not si:
                if dst == 'A':
                    return bytes((0x3A, *word(sm)))
                if dst in PAIR:
                    prefix = (0x2A,) if dst == 'HL' else (0xED, 0x4B + 16 * PAIR[dst])
                    return bytes((*prefix, *word(sm)))
                if dst in INDEX:
                    return bytes((INDEX[dst], 0x2A, *word(sm)))
                fail()
            if dm is not None and dst != '(HL)' and not di:
                if src == 'A':
                    return bytes((0x32, *word(dm)))
                if src in PAIR:
                    prefix = (0x22,) if src == 'HL' else (0xED, 0x43 + 16 * PAIR[src])
                    return bytes((*prefix, *word(dm)))
                if src in INDEX:
                    return bytes((INDEX[src], 0x22, *word(dm)))
                fail()
            if dst in PAIR and sm is None and src not in REG and src not in INDEX and src not in PAIR:
                return bytes((0x01 + 16 * PAIR[dst], *word(args[1])))
            if dst in INDEX and sm is None and src not in REG and src not in PAIR and src not in INDEX:
                return bytes((INDEX[dst], 0x21, *word(args[1])))
            if dst in REG and sm is None and src not in PAIR and src not in INDEX:
                return bytes((0x06 + 8 * REG[dst], byte(args[1])))
            fail()

        if mnemonic in ('INC', 'DEC') and len(args) == 1:
            reg = upper[0]
            idx = indexed(args[0])
            if idx:
                prefix, offset = idx
                return bytes((prefix, 0x34 if mnemonic == 'INC' else 0x35, displacement(offset)))
            if reg in REG:
                return bytes(((0x04 if mnemonic == 'INC' else 0x05) + 8 * REG[reg],))
            if reg in PAIR:
                return bytes(((0x03 if mnemonic == 'INC' else 0x0B) + 16 * PAIR[reg],))
            if reg in INDEX:
                return bytes((INDEX[reg], 0x23 if mnemonic == 'INC' else 0x2B))
            fail()

        if mnemonic in ALU:
            if len(args) == 2 and upper[0] in ('HL', 'IX', 'IY'):
                dst, src = upper
                if mnemonic == 'ADD' and dst in INDEX:
                    pairs = {'BC': 0, 'DE': 1, dst: 2, 'SP': 3}
                    if src in pairs:
                        return bytes((INDEX[dst], 0x09 + 16 * pairs[src]))
                if dst == 'HL' and src in PAIR:
                    if mnemonic == 'ADD':
                        return bytes((0x09 + 16 * PAIR[src],))
                    if mnemonic in ('ADC', 'SBC'):
                        return bytes((0xED, (0x4A if mnemonic == 'ADC' else 0x42) + 16 * PAIR[src]))
                fail()
            if len(args) == 2 and upper[0] == 'A':
                expr, reg = args[1], upper[1]
            elif len(args) == 1 and mnemonic not in ('ADD', 'ADC', 'SBC'):
                expr, reg = args[0], upper[0]
            else:
                fail()
            idx = indexed(expr)
            if idx:
                prefix, offset = idx
                return bytes((prefix, ALU[mnemonic] + 6, displacement(offset)))
            if reg in REG:
                return bytes((ALU[mnemonic] + REG[reg],))
            if indirect(expr) is not None or reg in PAIR or reg in INDEX:
                fail()
            return bytes((ALU[mnemonic] + 0x46, byte(expr)))

        if mnemonic in ROTATE or mnemonic in BIT_OP:
            if mnemonic in ROTATE and len(args) == 1:
                base, expr = ROTATE[mnemonic], args[0]
            elif mnemonic in BIT_OP and len(args) == 2:
                bit = number(args[0], 0, 7, 'bit number')
                base, expr = BIT_OP[mnemonic] + 8 * bit, args[1]
            else:
                fail()
            idx = indexed(expr)
            if idx:
                prefix, offset = idx
                return bytes((prefix, 0xCB, displacement(offset), base + 6))
            reg = expr.upper().replace(' ', '')
            if reg not in REG:
                fail()
            return bytes((0xCB, base + REG[reg]))

        if mnemonic in ('JP', 'JR', 'CALL', 'RET', 'DJNZ'):
            if mnemonic == 'RET' and not args:
                return bytes((0xC9,))
            if mnemonic == 'RET' and len(args) == 1 and upper[0] in COND:
                return bytes((0xC0 + 8 * COND[upper[0]],))
            if mnemonic == 'JP' and len(args) == 1:
                if upper[0] == '(HL)':
                    return bytes((0xE9,))
                if upper[0] in ('(IX)', '(IY)'):
                    return bytes((INDEX[upper[0][1:-1]], 0xE9))
            if mnemonic == 'DJNZ' and len(args) == 1:
                if indirect(args[0]) is not None:
                    fail()
                return bytes((0x10, relative(args[0])))
            if mnemonic in ('JP', 'JR', 'CALL') and len(args) == 1:
                if indirect(args[0]) is not None:
                    fail()
                if mnemonic == 'JR':
                    return bytes((0x18, relative(args[0])))
                return bytes((0xC3 if mnemonic == 'JP' else 0xCD, *word(args[0])))
            if mnemonic in ('JP', 'JR', 'CALL') and len(args) == 2 and upper[0] in COND:
                if indirect(args[1]) is not None:
                    fail()
                condition = COND[upper[0]]
                if mnemonic == 'JR':
                    if condition > 3:
                        fail()
                    return bytes((0x20 + 8 * condition, relative(args[1])))
                opcode = (0xC2 if mnemonic == 'JP' else 0xC4) + 8 * condition
                return bytes((opcode, *word(args[1])))
            fail()

        if mnemonic in ('PUSH', 'POP') and len(args) == 1:
            reg = upper[0]
            base = 0xC5 if mnemonic == 'PUSH' else 0xC1
            if reg in STACK:
                return bytes((base + 16 * STACK[reg],))
            if reg in INDEX:
                return bytes((INDEX[reg], 0xE5 if mnemonic == 'PUSH' else 0xE1))
            fail()
        if mnemonic == 'EX' and len(args) == 2:
            if upper == ['DE', 'HL']:
                return bytes((0xEB,))
            if upper == ['AF', "AF'"]:
                return bytes((0x08,))
            if upper[0] == '(SP)' and upper[1] in ('HL', 'IX', 'IY'):
                reg = upper[1]
                return bytes(([INDEX[reg]] if reg in INDEX else []) + [0xE3])
            fail()
        if mnemonic == 'RST' and len(args) == 1:
            vector = number(args[0], 0, 56, 'RST address')
            if vector % 8:
                fail()
            return bytes((0xC7 + vector,))
        if mnemonic == 'IM' and len(args) == 1:
            mode = number(args[0], 0, 2, 'interrupt mode')
            return bytes((0xED, (0x46, 0x56, 0x5E)[mode]))
        if mnemonic == 'IN' and len(args) == 2:
            dst, src = upper
            if src == '(C)' and dst in REG and dst != '(HL)':
                return bytes((0xED, 0x40 + 8 * REG[dst]))
            port = indirect(args[1])
            if dst == 'A' and port is not None and src not in ('(BC)', '(DE)', '(HL)', '(SP)') and not indexed(args[1]):
                return bytes((0xDB, byte(port)))
            fail()
        if mnemonic == 'OUT' and len(args) == 2:
            dst, src = upper
            if dst == '(C)' and src in REG and src != '(HL)':
                return bytes((0xED, 0x41 + 8 * REG[src]))
            port = indirect(args[0])
            if src == 'A' and port is not None and dst not in ('(BC)', '(DE)', '(HL)', '(SP)') and not indexed(args[0]):
                return bytes((0xD3, byte(port)))
            fail()
        fail()


SPEC = Z80()


def assemble(source: str, source_name: str = 'source', base_dir: str = ''):
    from engine import assemble as engine_assemble
    return engine_assemble(source, SPEC, source_name, base_dir)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
