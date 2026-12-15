#!/usr/bin/env python3
"""Intel 8080 assembler definition for the shared two-pass engine."""
from __future__ import annotations

import sys

from engine import AsmError, CpuSpec, eval_expr, run_cli

FIXED = {
    'NOP': 0x00, 'RLC': 0x07, 'RRC': 0x0F, 'RAL': 0x17, 'RAR': 0x1F,
    'DAA': 0x27, 'CMA': 0x2F, 'STC': 0x37, 'CMC': 0x3F, 'HLT': 0x76,
    'RET': 0xC9, 'XTHL': 0xE3, 'PCHL': 0xE9, 'XCHG': 0xEB,
    'DI': 0xF3, 'SPHL': 0xF9, 'EI': 0xFB,
}
REG_ALU = {'ADD': 0x80, 'ADC': 0x88, 'SUB': 0x90, 'SBB': 0x98,
           'ANA': 0xA0, 'XRA': 0xA8, 'ORA': 0xB0, 'CMP': 0xB8}
REG_INC = {'INR': 0x04, 'DCR': 0x05}
PAIR = {'INX': 0x03, 'DCX': 0x0B, 'DAD': 0x09}
STACK = {'PUSH': 0xC5, 'POP': 0xC1}
IMM8 = {'ADI': 0xC6, 'ACI': 0xCE, 'SUI': 0xD6, 'SBI': 0xDE,
        'ANI': 0xE6, 'XRI': 0xEE, 'ORI': 0xF6, 'CPI': 0xFE,
        'IN': 0xDB, 'OUT': 0xD3}
IMM16 = {'SHLD': 0x22, 'LHLD': 0x2A, 'STA': 0x32, 'LDA': 0x3A,
         'JMP': 0xC3, 'CALL': 0xCD}
CONDITIONS = ('NZ', 'Z', 'NC', 'C', 'PO', 'PE', 'P', 'M')
for index, condition in enumerate(CONDITIONS):
    FIXED['R' + condition] = 0xC0 + index * 8
    IMM16['J' + condition] = 0xC2 + index * 8
    IMM16['C' + condition] = 0xC4 + index * 8

REGISTERS = {name: index for index, name in enumerate(('B', 'C', 'D', 'E', 'H', 'L', 'M', 'A'))}
PAIRS = {'B': 0, 'D': 1, 'H': 2, 'SP': 3}
STACK_PAIRS = {'B': 0, 'D': 1, 'H': 2, 'PSW': 3}


def register(value: str, table: dict[str, int]) -> int:
    name = value.strip().upper()
    if name not in table:
        raise AsmError(f'invalid register: {value!r}')
    return table[name]


def operands(operand: str, count: int) -> list[str]:
    parts = [part.strip() for part in operand.split(',')]
    if len(parts) != count or not all(parts):
        raise AsmError(f'expected {count} operand(s)')
    return parts


class Intel8080(CpuSpec):
    name = 'Intel 8080'
    word_endian = 'little'
    fixed = FIXED
    known_words = (set(FIXED) | set(REG_ALU) | set(REG_INC) | set(PAIR) | set(STACK)
                   | set(IMM8) | set(IMM16) | {'MOV', 'MVI', 'LXI', 'LDAX', 'STAX', 'RST'})

    def size(self, mnemonic: str, operand: str, symbols: dict[str, int], pc: int) -> int:
        return len(self.encode(mnemonic, operand, symbols, pc, False))

    def emit(self, mnemonic: str, operand: str, symbols: dict[str, int],
             pc: int, size_hint: int) -> bytes:
        return self.encode(mnemonic, operand, symbols, pc, True)

    def encode(self, mnemonic: str, operand: str, symbols: dict[str, int],
               pc: int, strict: bool) -> bytes:
        def value(expression: str, width: int) -> bytes:
            if not expression.strip():
                raise AsmError('missing expression')
            number = eval_expr(expression, symbols, pc, wrap=False) if strict else 0
            bits = width * 8
            if not -(1 << (bits - 1)) <= number < (1 << bits):
                raise AsmError(f'value {number} does not fit in {bits} bits')
            return (number & ((1 << (width * 8)) - 1)).to_bytes(width, 'little')

        if mnemonic in self.fixed:
            if operand.strip():
                raise AsmError(f'{mnemonic} does not take an operand')
            return bytes([self.fixed[mnemonic]])
        if mnemonic == 'MOV':
            dest, src = operands(operand, 2)
            d, s = register(dest, REGISTERS), register(src, REGISTERS)
            if d == s == 6:
                raise AsmError('MOV M,M encodes HLT')
            return bytes([0x40 | (d << 3) | s])
        if mnemonic in ('MVI', 'LXI'):
            reg, expression = operands(operand, 2)
            if mnemonic == 'MVI':
                return bytes([0x06 | (register(reg, REGISTERS) << 3)]) + value(expression, 1)
            return bytes([0x01 | (register(reg, PAIRS) << 4)]) + value(expression, 2)
        if mnemonic in REG_ALU or mnemonic in REG_INC:
            reg, = operands(operand, 1)
            index = register(reg, REGISTERS)
            op = REG_ALU[mnemonic] | index if mnemonic in REG_ALU else REG_INC[mnemonic] | (index << 3)
            return bytes([op])
        if mnemonic in PAIR or mnemonic in STACK or mnemonic in ('LDAX', 'STAX'):
            reg, = operands(operand, 1)
            if mnemonic in ('LDAX', 'STAX'):
                pair = register(reg, {'B': 0, 'D': 1})
                base = 0x0A if mnemonic == 'LDAX' else 0x02
            elif mnemonic in STACK:
                pair, base = register(reg, STACK_PAIRS), STACK[mnemonic]
            else:
                pair, base = register(reg, PAIRS), PAIR[mnemonic]
            return bytes([base | (pair << 4)])
        if mnemonic in IMM8 or mnemonic in IMM16:
            opcode, width = (IMM8[mnemonic], 1) if mnemonic in IMM8 else (IMM16[mnemonic], 2)
            return bytes([opcode]) + value(operand, width)
        if mnemonic == 'RST':
            number = eval_expr(operand, symbols, pc, wrap=False) if strict else 0
            if not 0 <= number <= 7:
                raise AsmError('RST vector must be 0..7')
            return bytes([0xC7 | (number << 3)])
        raise AsmError(f'unknown mnemonic: {mnemonic}')


SPEC = Intel8080()


def assemble(source: str, source_name: str = 'source', base_dir: str = ''):
    from engine import assemble as engine_assemble
    return engine_assemble(source, SPEC, source_name, base_dir)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
