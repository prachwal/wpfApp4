#!/usr/bin/env python3
"""Motorola MC6809 instruction set for the shared assembler.

Unqualified memory addresses use extended addressing. Prefix an address with
< for direct or > for extended. Indexed offsets select 5, 8 or 16 bits;
< and > force 8 and 16 bits. PCR operands denote target addresses.
"""
from __future__ import annotations

import sys

from engine import AsmError, CpuSpec, eval_expr, run_cli

INHERENT = {
    'NOP': 0x12, 'SYNC': 0x13, 'DAA': 0x19, 'SEX': 0x1D, 'RTS': 0x39,
    'ABX': 0x3A, 'RTI': 0x3B, 'MUL': 0x3D, 'SWI': 0x3F,
    'SWI2': 0x103F, 'SWI3': 0x113F,
}
BRANCH_NAMES = 'BRA BRN BHI BLS BCC BCS BNE BEQ BVC BVS BPL BMI BGE BLT BGT BLE'.split()
RELATIVE = {name: 0x20 + index for index, name in enumerate(BRANCH_NAMES)}
RELATIVE['BSR'] = 0x8D
RELATIVE['LBRA'] = 0x16
RELATIVE['LBSR'] = 0x17
RELATIVE.update({'L' + name: 0x1020 + index for index, name in enumerate(BRANCH_NAMES) if index})
SPECIAL = {'EXG': 0x1E, 'TFR': 0x1F, 'PSHS': 0x34, 'PULS': 0x35, 'PSHU': 0x36, 'PULU': 0x37}

# Each entry maps available addressing modes to the full opcode, including
# the page prefix. Immediate width is in bytes.
MEMORY: dict[str, dict[str, int]] = {}
IMM_WIDTH: dict[str, int] = {}


def memory(name: str, immediate: int | None, direct: int, width: int = 1):
    modes = {'direct': direct, 'indexed': direct + 0x10, 'extended': direct + 0x20}
    if immediate is not None:
        modes['immediate'] = immediate
        IMM_WIDTH[name] = width
    MEMORY[name] = modes


for name, low in {'NEG': 0, 'COM': 3, 'LSR': 4, 'ROR': 6, 'ASR': 7, 'ASL': 8,
                  'ROL': 9, 'DEC': 10, 'INC': 12, 'TST': 13, 'JMP': 14, 'CLR': 15}.items():
    MEMORY[name] = {'direct': low, 'indexed': 0x60 + low, 'extended': 0x70 + low}
    if name != 'JMP':
        INHERENT[name + 'A'] = 0x40 + low
        INHERENT[name + 'B'] = 0x50 + low

for acc, base in (('A', 0x80), ('B', 0xC0)):
    for name, low in {'SUB': 0, 'CMP': 1, 'SBC': 2, 'AND': 4, 'BIT': 5, 'LD': 6,
                      'ST': 7, 'EOR': 8, 'ADC': 9, 'OR': 10, 'ADD': 11}.items():
        memory(name + acc, None if name == 'ST' else base + low, base + low + 0x10)

for name, imm, direct in (
    ('SUBD', 0x83, 0x93), ('ADDD', 0xC3, 0xD3), ('CMPX', 0x8C, 0x9C),
    ('LDD', 0xCC, 0xDC), ('LDX', 0x8E, 0x9E), ('LDU', 0xCE, 0xDE),
    ('STD', None, 0xDD), ('STX', None, 0x9F), ('STU', None, 0xDF),
    ('JSR', None, 0x9D), ('CMPD', 0x1083, 0x1093), ('CMPY', 0x108C, 0x109C),
    ('LDY', 0x108E, 0x109E), ('STY', None, 0x109F), ('LDS', 0x10CE, 0x10DE),
    ('STS', None, 0x10DF), ('CMPU', 0x1183, 0x1193), ('CMPS', 0x118C, 0x119C),
):
    memory(name, imm, direct, 2)

for name, opcode in {'ORCC': 0x1A, 'ANDCC': 0x1C, 'CWAI': 0x3C}.items():
    MEMORY[name] = {'immediate': opcode}
    IMM_WIDTH[name] = 1

for name, opcode in {'LEAX': 0x30, 'LEAY': 0x31, 'LEAS': 0x32, 'LEAU': 0x33}.items():
    MEMORY[name] = {'indexed': opcode}

ALIASES = {'BHS': 'BCC', 'BLO': 'BCS', 'LBHS': 'LBCC', 'LBLO': 'LBCS',
           'LSL': 'ASL', 'LSLA': 'ASLA', 'LSLB': 'ASLB'}
REGISTERS = {'D': 0, 'X': 1, 'Y': 2, 'U': 3, 'S': 4, 'PC': 5,
             'A': 8, 'B': 9, 'CC': 10, 'DP': 11}
STACK_BITS = {'CC': 1, 'A': 2, 'B': 4, 'DP': 8, 'X': 16, 'Y': 32, 'PC': 128, 'D': 6}
INDEX_REG = {'X': 0, 'Y': 0x20, 'U': 0x40, 'S': 0x60}


def opcode_bytes(opcode: int) -> bytes:
    return opcode.to_bytes(2 if opcode > 0xFF else 1, 'big')


def resolve(expr: str, symbols: dict[str, int], pc: int, strict: bool) -> int | None:
    try:
        return eval_expr(expr, symbols, pc)
    except AsmError as ex:
        if strict or not str(ex).startswith('unknown symbol:'):
            raise
        return None


def signed(value: int) -> int:
    return value - 0x10000 if value & 0x8000 else value


def register_pair(operand: str) -> bytes:
    names = [name.strip().upper() for name in operand.split(',')]
    if len(names) != 2 or any(name not in REGISTERS for name in names):
        raise AsmError('expected two registers, e.g. X,Y')
    first, second = (REGISTERS[name] for name in names)
    if (first < 8) != (second < 8):
        raise AsmError('registers must have the same width')
    return bytes([(first << 4) | second])


def stack_mask(mnemonic: str, operand: str) -> bytes:
    bits = {**STACK_BITS, 'U' if mnemonic.endswith('S') else 'S': 64}
    mask = 0
    for name in operand.split(','):
        name = name.strip().upper()
        if name not in bits:
            raise AsmError(f'invalid {mnemonic} register: {name}')
        if mask & bits[name]:
            raise AsmError(f'duplicate stack register: {name}')
        mask |= bits[name]
    return bytes([mask])


def indexed(operand: str, symbols: dict[str, int], pc: int, op_len: int,
            strict: bool, size_hint: int | None) -> bytes:
    indirect = operand.startswith('[') and operand.endswith(']')
    if operand.startswith('[') != operand.endswith(']'):
        raise AsmError('unbalanced indexed brackets')
    if indirect:
        operand = operand[1:-1].strip()
    if ',' not in operand:
        if not indirect:
            raise AsmError('indexed operand needs a register')
        value = resolve(operand, symbols, pc, strict) or 0
        return bytes([0x9F, value >> 8, value & 255])
    offset, register = (part.strip() for part in operand.rsplit(',', 1))
    register = register.upper()
    if register == 'PCR':
        force = offset[:1] if offset[:1] in ('<', '>') else ''
        value = resolve(offset[1:] if force else offset, symbols, pc, strict)
        # A forward reference uses 16 bits in pass one.
        use_short = force == '<' or (not force and value is not None and
                    -128 <= signed((value - (pc + op_len + 2)) & 0xFFFF) <= 127)
        if size_hint is not None:
            use_short = size_hint == op_len + 2
        width = 1 if use_short else 2
        displacement = signed(((value or 0) - (pc + op_len + 1 + width)) & 0xFFFF)
        if strict and width == 1 and not -128 <= displacement <= 127:
            raise AsmError('PCR offset out of range')
        return bytes([(0x9C if indirect else 0x8C) + (width - 1)]) + (
            displacement & ((1 << (width * 8)) - 1)).to_bytes(width, 'big')
    update = 0
    if register.endswith('++'):
        register, update = register[:-2], 1
    elif register.endswith('+'):
        register, update = register[:-1], 0
        if indirect:
            raise AsmError('indirect postincrement requires ++')
        update = 0x10
    elif register.startswith('--'):
        register, update = register[2:], 3
    elif register.startswith('-'):
        register, update = register[1:], 2
        if indirect:
            raise AsmError('indirect predecrement requires --')
    if register not in INDEX_REG:
        raise AsmError(f'invalid index register: {register}')
    base = INDEX_REG[register]
    if update:
        if offset:
            raise AsmError('auto-update cannot have an offset')
        mode = 0 if update == 0x10 else update
        return bytes([0x80 | base | (0x10 if indirect else 0) | mode])
    if not offset:
        return bytes([0x84 | base | (0x10 if indirect else 0)])
    if offset.upper() in ('A', 'B', 'D'):
        mode = {'A': 6, 'B': 5, 'D': 11}[offset.upper()]
        return bytes([0x80 | base | (0x10 if indirect else 0) | mode])
    force = offset[:1] if offset[:1] in ('<', '>') else ''
    value = resolve(offset[1:] if force else offset, symbols, pc, strict)
    number = signed(value) if value is not None else None
    if size_hint is not None:
        width = size_hint - op_len
    elif force == '>':
        width = 3
    elif force == '<':
        width = 2
    elif number is None:
        width = 3
    elif not indirect and -16 <= number <= 15:
        width = 1
    elif -128 <= number <= 127:
        width = 2
    else:
        width = 3
    if width == 1:
        if strict and (number is None or not -16 <= number <= 15):
            raise AsmError('5-bit index offset out of range')
        if number == 0:
            return bytes([0x84 | base])
        return bytes([base | ((number or 0) & 31)])
    if width == 2:
        if strict and (number is None or not -128 <= number <= 127):
            raise AsmError('8-bit index offset out of range')
        return bytes([0x88 | base | (0x10 if indirect else 0), (number or 0) & 255])
    return bytes([0x89 | base | (0x10 if indirect else 0),
                  ((number or 0) >> 8) & 255, (number or 0) & 255])


class M6809(CpuSpec):
    name = 'Motorola 6809'
    known_words = set(INHERENT) | set(RELATIVE) | set(SPECIAL) | set(MEMORY) | set(ALIASES)

    def alias(self, mnemonic: str) -> str:
        return ALIASES.get(mnemonic, mnemonic)

    def size(self, mnemonic: str, operand: str, symbols: dict[str, int], pc: int) -> int:
        return len(self.encode(mnemonic, operand, symbols, pc, False, None))

    def emit(self, mnemonic: str, operand: str, symbols: dict[str, int],
             pc: int, size_hint: int) -> bytes:
        return self.encode(mnemonic, operand, symbols, pc, True, size_hint)

    def encode(self, mnemonic: str, operand: str, symbols: dict[str, int], pc: int,
               strict: bool, size_hint: int | None) -> bytes:
        operand = operand.strip()
        if mnemonic in INHERENT:
            if operand:
                raise AsmError(f'{mnemonic} does not take an operand')
            return opcode_bytes(INHERENT[mnemonic])
        if mnemonic in SPECIAL:
            post = register_pair(operand) if mnemonic in ('TFR', 'EXG') else stack_mask(mnemonic, operand)
            return opcode_bytes(SPECIAL[mnemonic]) + post
        if mnemonic in RELATIVE:
            op = opcode_bytes(RELATIVE[mnemonic])
            width = 2 if mnemonic.startswith('LB') else 1
            target = resolve(operand, symbols, pc, strict)
            displacement = signed(((target or 0) - (pc + len(op) + width)) & 0xFFFF)
            if strict and width == 1 and not -128 <= displacement <= 127:
                raise AsmError(f'{mnemonic} branch out of range ({displacement})')
            return op + (displacement & ((1 << (width * 8)) - 1)).to_bytes(width, 'big')
        if mnemonic not in MEMORY:
            raise AsmError(f'unknown mnemonic: {mnemonic}')
        modes = MEMORY[mnemonic]
        if operand.startswith('#'):
            mode = 'immediate'
            expression = operand[1:]
        elif ',' in operand or operand.startswith('['):
            mode = 'indexed'
        elif operand.startswith('<'):
            mode = 'direct'
            expression = operand[1:]
        else:
            mode = 'extended'
            expression = operand[1:] if operand.startswith('>') else operand
        if mode not in modes:
            raise AsmError(f'{mnemonic} does not support {mode} addressing')
        op = opcode_bytes(modes[mode])
        if mode == 'indexed':
            return op + indexed(operand, symbols, pc, len(op), strict, size_hint)
        value = resolve(expression, symbols, pc, strict) or 0
        width = IMM_WIDTH[mnemonic] if mode == 'immediate' else 1 if mode == 'direct' else 2
        signed_byte = mode == 'immediate' and value >= 0xFF80
        if strict and width == 1 and value > 255 and not signed_byte:
            raise AsmError(f'{mode} value ${value:04X} does not fit in a byte')
        return op + (value & ((1 << (width * 8)) - 1)).to_bytes(width, 'big')


SPEC = M6809()


def assemble(source: str, source_name: str = 'source', base_dir: str = ''):
    from engine import assemble as engine_assemble
    return engine_assemble(source, SPEC, source_name, base_dir)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
