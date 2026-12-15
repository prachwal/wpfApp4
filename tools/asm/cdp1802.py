#!/usr/bin/env python3
"""CDP1802 CPU definition for the shared assembler engine (tools/asm/engine.py).

Covers the base RCA CDP1802 instruction set plus CPU-specific conveniences:

    - SCRT: CALL expr (SEP R4 + 16-bit big-endian address), RETN/EXIT (SEP R5),
    - LOAD Rn, expr (LDI HI / PHI / LDI LO / PLO macro, 6 bytes),
    - alternate mnemonics from RCA MPM-201A: BPZ/BGE = BDF, BM/BL = BNF,
      NBR (short "no branch"), NLBR (long "no branch"), LSQ = LSIE,
      ADDI = ADCI, RSHR = SHRC, RSHL = SHLC.

Short branches carry a page-local target; the engine records the statement
start so the page check uses the same address in both passes. Opcode 0x68
stays reserved (undefined in the base model, matches Cdp1802Registry).
"""
from __future__ import annotations

import sys

from engine import AsmError, CpuSpec, run_cli

REG_OPS = {  # mnemonic -> base opcode
    'LDN': 0x00, 'INC': 0x10, 'DEC': 0x20, 'LDA': 0x40, 'STR': 0x50,
    'GLO': 0x80, 'GHI': 0x90, 'PLO': 0xA0, 'PHI': 0xB0, 'SEP': 0xD0, 'SEX': 0xE0,
}
IMM_OPS = {  # mnemonic -> opcode (one immediate byte follows)
    'LDI': 0xF8, 'ORI': 0xF9, 'ANI': 0xFA, 'XRI': 0xFB,
    'ADI': 0xFC, 'SDI': 0xFD, 'SMI': 0xFF, 'ADCI': 0x7C, 'SDBI': 0x7D, 'SMBI': 0x7F,
}
SHORT_BRANCHES = {  # mnemonic -> opcode (page-local target byte follows)
    'BR': 0x30, 'BQ': 0x31, 'BZ': 0x32, 'BDF': 0x33,
    'B1': 0x34, 'B2': 0x35, 'B3': 0x36, 'B4': 0x37,
    'NBR': 0x38, 'BNQ': 0x39, 'BNZ': 0x3A, 'BNF': 0x3B,
    'BN1': 0x3C, 'BN2': 0x3D, 'BN3': 0x3E, 'BN4': 0x3F,
}
LONG_BRANCHES = {  # mnemonic -> opcode (full 16-bit target follows)
    'LBR': 0xC0, 'LBQ': 0xC1, 'LBZ': 0xC2, 'LBDF': 0xC3,
    'NLBR': 0xC8, 'LBNQ': 0xC9, 'LBNZ': 0xCA, 'LBNF': 0xCB,
}
SIMPLE_OPS = {
    'IDL': 0x00, 'IRX': 0x60, 'RET': 0x70, 'DIS': 0x71, 'LDXA': 0x72, 'STXD': 0x73,
    'ADC': 0x74, 'SDB': 0x75, 'SHRC': 0x76, 'SMB': 0x77, 'SAV': 0x78, 'MARK': 0x79,
    'REQ': 0x7A, 'SEQ': 0x7B, 'SHLC': 0x7E, 'NOP': 0xC4, 'LSNQ': 0xC5, 'LSNZ': 0xC6,
    'LSNF': 0xC7, 'LSKP': 0xC8, 'LSNIE': 0xCC, 'LSIE': 0xCD, 'LSZ': 0xCE, 'LSDF': 0xCF,
    'LDX': 0xF0, 'OR': 0xF1, 'AND': 0xF2, 'XOR': 0xF3, 'ADD': 0xF4, 'SD': 0xF5,
    'SHR': 0xF6, 'SM': 0xF7, 'SHL': 0xFE, 'RETN': 0xD5,
}
ALIASES = {  # alternate mnemonics -> canonical mnemonic
    'BPZ': 'BDF', 'BGE': 'BDF', 'BM': 'BNF', 'BL': 'BNF',
    'LSQ': 'LSIE', 'ADDI': 'ADCI', 'RSHR': 'SHRC', 'RSHL': 'SHLC', 'EXIT': 'RETN',
}


class Cdp1802(CpuSpec):
    name = 'CDP1802'
    known_words = (set(REG_OPS) | set(IMM_OPS) | set(SHORT_BRANCHES) | set(LONG_BRANCHES)
                   | set(SIMPLE_OPS) | set(ALIASES)
                   | {'OUT', 'INP', 'SKP', 'CALL', 'RETN', 'LOAD'})

    def alias(self, mnemonic: str) -> str:
        return ALIASES.get(mnemonic, mnemonic)

    def size(self, mnemonic: str, operand: str, symbols: dict[str, int], pc: int) -> int:
        if mnemonic in REG_OPS or mnemonic in SIMPLE_OPS:
            return 1
        if mnemonic in IMM_OPS:
            return 2
        if mnemonic in SHORT_BRANCHES:
            return 2
        if mnemonic in LONG_BRANCHES or mnemonic == 'CALL':
            return 3
        if mnemonic == 'LOAD':
            return 6
        if mnemonic in ('OUT', 'INP', 'SKP'):
            return 1
        raise AsmError(f'unknown mnemonic: {mnemonic}')

    def emit(self, mnemonic: str, operand: str, symbols: dict[str, int],
             pc: int, size_hint: int) -> bytes:
        from engine import eval_expr, tokenize
        if mnemonic == 'LOAD':
            reg = register_number(operand.partition(',')[0], pc)
            value = eval_expr(operand.partition(',')[2], symbols, pc)
            return bytes([0xF8, (value >> 8) & 0xFF, 0xB0 | reg, 0xF8, value & 0xFF, 0xA0 | reg])
        if mnemonic == 'CALL':
            target = eval_expr(operand, symbols, pc)
            return bytes([0xD4, (target >> 8) & 0xFF, target & 0xFF])
        if mnemonic in REG_OPS:
            reg = register_number(operand, pc)
            if mnemonic == 'LDN' and reg == 0:
                raise AsmError('LDN does not support R0 (opcode 00 is IDL)')
            return bytes([REG_OPS[mnemonic] | reg])
        if mnemonic in SIMPLE_OPS:
            if operand:
                raise AsmError(f'{mnemonic} does not take an operand')
            return bytes([SIMPLE_OPS[mnemonic]])
        if mnemonic in IMM_OPS:
            return bytes([IMM_OPS[mnemonic], eval_expr(operand, symbols, pc) & 0xFF])
        if mnemonic in SHORT_BRANCHES:
            target = eval_expr(operand, symbols, pc)
            if (target & 0xFF00) != ((pc + 1) & 0xFF00):
                raise AsmError(f'short branch to ${target:04X} leaves the page')
            return bytes([SHORT_BRANCHES[mnemonic], target & 0xFF])
        if mnemonic in LONG_BRANCHES:
            target = eval_expr(operand, symbols, pc)
            return bytes([LONG_BRANCHES[mnemonic], (target >> 8) & 0xFF, target & 0xFF])
        if mnemonic in ('OUT', 'INP'):
            port = eval_expr(operand, symbols, pc)
            if not 1 <= port <= 7:
                raise AsmError(f'{mnemonic} port must be 1..7')
            return bytes([(0x60 if mnemonic == 'OUT' else 0x68) | port])
        if mnemonic == 'SKP':
            if operand:
                raise AsmError('SKP does not take an operand')
            return bytes([0x38])
        raise AsmError(f'unhandled statement {mnemonic}')


def register_number(operand: str, pc: int) -> int:
    from engine import tokenize
    tokens = tokenize(operand)
    if len(tokens) != 1:
        raise AsmError('expected a single register R0..R15')
    token = tokens[0]
    if token.upper().startswith('R') and token[1:].isdigit():
        reg = int(token[1:])
    elif token.isdigit():
        reg = int(token)
    else:
        raise AsmError(f'expected a register R0..R15, got {token!r}')
    if not 0 <= reg <= 15:
        raise AsmError('register number must be 0..15')
    return reg


SPEC = Cdp1802()


def assemble(source: str, source_name: str = 'source', base_dir: str = ''):
    from engine import assemble as engine_assemble
    return engine_assemble(source, SPEC, source_name, base_dir)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
