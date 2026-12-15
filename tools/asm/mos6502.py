#!/usr/bin/env python3
"""MOS 6502 CPU definition for the shared assembler engine (tools/asm/engine.py).

Covers the documented 6502 instruction set (56 mnemonics, 151 opcodes). The
opcode table is generated from src/Emulation/WpfApp4.Emu.Cpu.Mos6502/
Disassembler6502.cs, so the assembler and the live debugger disassemble the
same instructions. Illegal opcodes are not supported.

Operand syntax and mode selection:

    - implied:           no operand (also ACCUMULATOR ops accept a bare 'A'),
    - immediate:         #expr,
    - accumulator:       A (ASL/LSR/ROL/ROR),
    - indirect:          (expr) — JMP only, (expr,X), (expr),Y — zero page,
    - indexed:           expr,X / expr,Y,
    - relative:          expr — branches, target must be in -128..+127.

DW/WORD stores little-endian (6502 byte order).

Zero page vs absolute is resolved in pass 1: an address expression that is
fully resolvable at that point and fits in a byte assembles to zero page,
anything else (forward labels included) to absolute. Pass 2 encodes with the
recorded size, so both passes always agree.
"""
from __future__ import annotations

import sys

from engine import AsmError, CpuSpec, eval_expr, run_cli

OPCODES = {  # (mnemonic, mode) -> opcode; modes: Imp Acc Imm Zp ZpX ZpY Abs AbsX AbsY Ind IndX IndY Rel
    'ADC': [('IndX', 0x61), ('Zp', 0x65), ('Imm', 0x69), ('Abs', 0x6d), ('IndY', 0x71), ('ZpX', 0x75), ('AbsY', 0x79), ('AbsX', 0x7d)],
    'AND': [('IndX', 0x21), ('Zp', 0x25), ('Imm', 0x29), ('Abs', 0x2d), ('IndY', 0x31), ('ZpX', 0x35), ('AbsY', 0x39), ('AbsX', 0x3d)],
    'ASL': [('Zp', 0x06), ('Acc', 0x0a), ('Abs', 0x0e), ('ZpX', 0x16), ('AbsX', 0x1e)],
    'BCC': [('Rel', 0x90)],
    'BCS': [('Rel', 0xb0)],
    'BEQ': [('Rel', 0xf0)],
    'BIT': [('Zp', 0x24), ('Abs', 0x2c)],
    'BMI': [('Rel', 0x30)],
    'BNE': [('Rel', 0xd0)],
    'BPL': [('Rel', 0x10)],
    'BRK': [('Imp', 0x00)],
    'BVC': [('Rel', 0x50)],
    'BVS': [('Rel', 0x70)],
    'CLC': [('Imp', 0x18)],
    'CLD': [('Imp', 0xd8)],
    'CLI': [('Imp', 0x58)],
    'CLV': [('Imp', 0xb8)],
    'CMP': [('IndX', 0xc1), ('Zp', 0xc5), ('Imm', 0xc9), ('Abs', 0xcd), ('IndY', 0xd1), ('ZpX', 0xd5), ('AbsY', 0xd9), ('AbsX', 0xdd)],
    'CPX': [('Imm', 0xe0), ('Zp', 0xe4), ('Abs', 0xec)],
    'CPY': [('Imm', 0xc0), ('Zp', 0xc4), ('Abs', 0xcc)],
    'DEC': [('Zp', 0xc6), ('Abs', 0xce), ('ZpX', 0xd6), ('AbsX', 0xde)],
    'DEX': [('Imp', 0xca)],
    'DEY': [('Imp', 0x88)],
    'EOR': [('IndX', 0x41), ('Zp', 0x45), ('Imm', 0x49), ('Abs', 0x4d), ('IndY', 0x51), ('ZpX', 0x55), ('AbsY', 0x59), ('AbsX', 0x5d)],
    'INC': [('Zp', 0xe6), ('Abs', 0xee), ('ZpX', 0xf6), ('AbsX', 0xfe)],
    'INX': [('Imp', 0xe8)],
    'INY': [('Imp', 0xc8)],
    'JMP': [('Abs', 0x4c), ('Ind', 0x6c)],
    'JSR': [('Abs', 0x20)],
    'LDA': [('IndX', 0xa1), ('Zp', 0xa5), ('Imm', 0xa9), ('Abs', 0xad), ('IndY', 0xb1), ('ZpX', 0xb5), ('AbsY', 0xb9), ('AbsX', 0xbd)],
    'LDX': [('Imm', 0xa2), ('Zp', 0xa6), ('Abs', 0xae), ('ZpY', 0xb6), ('AbsY', 0xbe)],
    'LDY': [('Imm', 0xa0), ('Zp', 0xa4), ('Abs', 0xac), ('ZpX', 0xb4), ('AbsX', 0xbc)],
    'LSR': [('Zp', 0x46), ('Acc', 0x4a), ('Abs', 0x4e), ('ZpX', 0x56), ('AbsX', 0x5e)],
    'NOP': [('Imp', 0xea)],
    'ORA': [('IndX', 0x01), ('Zp', 0x05), ('Imm', 0x09), ('Abs', 0x0d), ('IndY', 0x11), ('ZpX', 0x15), ('AbsY', 0x19), ('AbsX', 0x1d)],
    'PHA': [('Imp', 0x48)],
    'PHP': [('Imp', 0x08)],
    'PLA': [('Imp', 0x68)],
    'PLP': [('Imp', 0x28)],
    'ROL': [('Zp', 0x26), ('Acc', 0x2a), ('Abs', 0x2e), ('ZpX', 0x36), ('AbsX', 0x3e)],
    'ROR': [('Zp', 0x66), ('Acc', 0x6a), ('Abs', 0x6e), ('ZpX', 0x76), ('AbsX', 0x7e)],
    'RTI': [('Imp', 0x40)],
    'RTS': [('Imp', 0x60)],
    'SBC': [('IndX', 0xe1), ('Zp', 0xe5), ('Imm', 0xe9), ('Abs', 0xed), ('IndY', 0xf1), ('ZpX', 0xf5), ('AbsY', 0xf9), ('AbsX', 0xfd)],
    'SEC': [('Imp', 0x38)],
    'SED': [('Imp', 0xf8)],
    'SEI': [('Imp', 0x78)],
    'STA': [('IndX', 0x81), ('Zp', 0x85), ('Abs', 0x8d), ('IndY', 0x91), ('ZpX', 0x95), ('AbsY', 0x99), ('AbsX', 0x9d)],
    'STX': [('Zp', 0x86), ('Abs', 0x8e), ('ZpY', 0x96)],
    'STY': [('Zp', 0x84), ('Abs', 0x8c), ('ZpX', 0x94)],
    'TAX': [('Imp', 0xaa)],
    'TAY': [('Imp', 0xa8)],
    'TSX': [('Imp', 0xba)],
    'TXA': [('Imp', 0x8a)],
    'TXS': [('Imp', 0x9a)],
    'TYA': [('Imp', 0x98)],
}

ACC_OPS = {mn for mn, entries in OPCODES.items() if any(mode == 'Acc' for mode, _ in entries)}

SIZE = {'Imp': 1, 'Acc': 1, 'Imm': 2, 'Rel': 2, 'Zp': 2, 'ZpX': 2, 'ZpY': 2,
        'IndX': 2, 'IndY': 2, 'Abs': 3, 'AbsX': 3, 'AbsY': 3, 'Ind': 3}


def modes(mnemonic: str) -> set[str]:
    return {mode for mode, _ in OPCODES.get(mnemonic, [])}


def available(mnemonic: str, mode: str) -> bool:
    return mode in modes(mnemonic)


def opcode(mnemonic: str, mode: str) -> int:
    for candidate, op in OPCODES[mnemonic]:
        if candidate == mode:
            return op
    raise AsmError(f'{mnemonic} does not support mode {mode}')


def classify(mnemonic: str, operand: str, symbols: dict[str, int], pc: int,
             size_hint: int | None = None, strict: bool = False) -> tuple[str, int]:
    """Returns (mode, value). Raises AsmError on syntax the mnemonic lacks.

    size_hint (from pass 1) breaks the zero-page/absolute tie in pass 2 so
    both passes always encode the same length. strict=True (pass 2, emit)
    requires every symbol to resolve; pass 1 tolerates forward references.
    """
    operand = operand.strip()
    if not operand or (operand.upper() == 'A' and mnemonic in ACC_OPS):
        if not operand and available(mnemonic, 'Imp'):
            return 'Imp', 0
        if available(mnemonic, 'Acc'):
            return 'Acc', 0
        raise AsmError(f'{mnemonic} needs an operand')
    if operand.startswith('#'):
        return 'Imm', indirect_value(operand[1:], symbols, pc, strict)
    if operand.startswith('('):
        close = match_paren(operand)
        if close is None:
            raise AsmError(f'unbalanced parentheses in operand: {operand!r}')
        inner = operand[1:close]
        suffix = operand[close + 1:].strip()
        if inner.upper().endswith(',X'):  # (expr,X): indexed indirect, X inside the parens
            if suffix:
                raise AsmError(f'unsupported indirect operand: {operand!r}')
            return 'IndX', indirect_value(inner[:-2], symbols, pc, strict)
        if suffix.upper() == ',Y':        # (expr),Y: indirect indexed, Y outside
            return 'IndY', indirect_value(inner, symbols, pc, strict)
        if not suffix:
            return 'Ind', indirect_value(inner, symbols, pc, strict)
        raise AsmError(f'unsupported indirect operand: {operand!r}')
    if operand.upper().endswith(',X'):
        return pick_zp_abs(mnemonic, operand[:-2], symbols, pc, 'Zp', 'ZpX', 'Abs', 'AbsX', size_hint, strict)
    if operand.upper().endswith(',Y'):
        return pick_zp_abs(mnemonic, operand[:-2], symbols, pc, 'Zp', 'ZpY', 'Abs', 'AbsY', size_hint, strict)
    if available(mnemonic, 'Rel') and not (available(mnemonic, 'Zp') or available(mnemonic, 'Abs')):
        # Branch mnemonics take a relative target (forward references allowed).
        return 'Rel', indirect_value(operand, symbols, pc, strict)
    return pick_zp_abs(mnemonic, operand, symbols, pc, 'Zp', None, 'Abs', None, size_hint, strict)


def pick_zp_abs(mnemonic: str, expr: str, symbols: dict[str, int], pc: int,
                 zp_mode: str | None, zp_indexed: str | None,
                 abs_mode: str, abs_indexed: str | None,
                 size_hint: int | None, strict: bool) -> tuple[str, int]:
    short_mode = zp_indexed or zp_mode
    long_mode = abs_indexed or abs_mode
    try:
        value = eval_expr(expr, symbols, pc)
    except AsmError:
        if strict:
            raise
        # Unresolvable in this pass (forward reference): assume absolute.
        if not available(mnemonic, long_mode):
            raise AsmError(f'{mnemonic} cannot take a forward-referenced address') from None
        return long_mode, 0
    short_fits = (short_mode is not None and available(mnemonic, short_mode)
                  and value <= 0xFF)
    if short_fits and size_hint != 3:
        return short_mode, value
    if not available(mnemonic, long_mode):
        raise AsmError(f'{mnemonic} does not support addressing for {expr!r}')
    return long_mode, value


def indirect_value(expr: str, symbols: dict[str, int], pc: int, strict: bool) -> int:
    if strict:
        return eval_expr(expr, symbols, pc)
    try:
        return eval_expr(expr, symbols, pc)
    except AsmError:
        # Fixed-size mode: pass 1 reserves the bytes, pass 2 resolves (and
        # reports the symbol if it is still unknown then).
        return 0


def match_paren(operand: str) -> int | None:
    depth = 0
    for i, ch in enumerate(operand):
        if ch == '(':
            depth += 1
        elif ch == ')':
            depth -= 1
            if depth == 0:
                return i
    return None


class Mos6502(CpuSpec):
    name = 'MOS 6502'
    known_words = set(OPCODES)
    word_endian = 'little'  # 6502 stores words low byte first

    def alias(self, mnemonic: str) -> str:
        return mnemonic

    def size(self, mnemonic: str, operand: str, symbols: dict[str, int], pc: int) -> int:
        if mnemonic not in OPCODES:
            raise AsmError(f'unknown mnemonic: {mnemonic}')
        mode, _ = classify(mnemonic, operand, symbols, pc)
        return SIZE[mode]

    def emit(self, mnemonic: str, operand: str, symbols: dict[str, int],
             pc: int, size_hint: int) -> bytes:
        mode, value = classify(mnemonic, operand, symbols, pc, size_hint, strict=True)
        if mode in ('Zp', 'ZpX', 'ZpY', 'IndX', 'IndY') and value > 0xFF:
            raise AsmError(f'address ${value:04X} does not fit zero page')
        if mode == 'Rel':
            offset = value - (pc + 2)
            if not -128 <= offset <= 127:
                raise AsmError(f'branch target ${value:04X} is out of range (offset {offset})')
            return bytes([opcode(mnemonic, mode), offset & 0xFF])
        if mode == 'Imp' or mode == 'Acc':
            return bytes([opcode(mnemonic, mode)])
        if mode == 'Imm':
            return bytes([opcode(mnemonic, mode), value & 0xFF])
        if mode in ('Abs', 'AbsX', 'AbsY', 'Ind'):
            return bytes([opcode(mnemonic, mode), value & 0xFF, (value >> 8) & 0xFF])
        return bytes([opcode(mnemonic, mode), value & 0xFF])


SPEC = Mos6502()


def assemble(source: str, source_name: str = 'source', base_dir: str = ''):
    from engine import assemble as engine_assemble
    return engine_assemble(source, SPEC, source_name, base_dir)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
