#!/usr/bin/env python3
"""Two-pass assembler for the base RCA CDP1802 instruction set.

Usage:
    python tools/cdp1802/asm1802.py program.a90 -o program.bin [--listing program.lst]

Syntax:
    - labels end with ':' and may sit on their own line,
    - comments start with ';',
    - directives: ORG <expr>, NAME EQU <expr> (also NAME: EQU), DB <expr|"text" [, ...]>,
      DW <expr [, ...]> (16-bit, big-endian), DS <expr> (reserve zero bytes), END,
    - expressions: decimal, $hex, 0xhex, 'c', labels, HI(expr)/LO(expr), + and -.

The emitted bytes follow the opcode map of src/Emulation/WpfApp4.Emu.Cpu.Cdp1802
(Cdp1802Registry); opcode 0x68 stays reserved (undefined in the base model).
"""
from __future__ import annotations

import argparse
import re
import sys

REG_OPS = {  # mnemonic -> (base opcode, register operand kind)
    'LDN': (0x00, 0x0F), 'INC': (0x10, 0x0F), 'DEC': (0x20, 0x0F),
    'LDA': (0x40, 0x0F), 'STR': (0x50, 0x0F), 'GLO': (0x80, 0x0F),
    'GHI': (0x90, 0x0F), 'PLO': (0xA0, 0x0F), 'PHI': (0xB0, 0x0F),
    'SEP': (0xD0, 0x0F), 'SEX': (0xE0, 0x0F),
}
IMM_OPS = {  # mnemonic -> opcode (one immediate byte follows)
    'LDI': 0xF8, 'ORI': 0xF9, 'ANI': 0xFA, 'XRI': 0xFB,
    'ADI': 0xFC, 'SDI': 0xFD, 'SMI': 0xFF, 'ADCI': 0x7C, 'SDBI': 0x7D, 'SMBI': 0x7F,
}
SHORT_BRANCHES = {  # mnemonic -> opcode (page-local target byte follows)
    'BR': 0x30, 'BQ': 0x31, 'BZ': 0x32, 'BDF': 0x33,
    'B1': 0x34, 'B2': 0x35, 'B3': 0x36, 'B4': 0x37,
    'BNQ': 0x39, 'BNZ': 0x3A, 'BNF': 0x3B,
    'BN1': 0x3C, 'BN2': 0x3D, 'BN3': 0x3E, 'BN4': 0x3F,
}
LONG_BRANCHES = {  # mnemonic -> opcode (full 16-bit target follows)
    'LBR': 0xC0, 'LBQ': 0xC1, 'LBZ': 0xC2, 'LBDF': 0xC3,
    'LBNQ': 0xC9, 'LBNZ': 0xCA, 'LBNF': 0xCB,
}
SIMPLE_OPS = {
    'IDL': 0x00, 'IRX': 0x60, 'RET': 0x70, 'DIS': 0x71, 'LDXA': 0x72, 'STXD': 0x73,
    'ADC': 0x74, 'SDB': 0x75, 'SHRC': 0x76, 'SMB': 0x77, 'SAV': 0x78, 'MARK': 0x79,
    'REQ': 0x7A, 'SEQ': 0x7B, 'SHLC': 0x7E, 'NOP': 0xC4, 'LSNQ': 0xC5, 'LSNZ': 0xC6,
    'LSNF': 0xC7, 'LSKP': 0xC8, 'LSNIE': 0xCC, 'LSIE': 0xCD, 'LSZ': 0xCE, 'LSDF': 0xCF,
    'LDX': 0xF0, 'OR': 0xF1, 'AND': 0xF2, 'XOR': 0xF3, 'ADD': 0xF4, 'SD': 0xF5,
    'SHR': 0xF6, 'SM': 0xF7, 'SHL': 0xFE,
}

KNOWN_WORDS = (set(REG_OPS) | set(IMM_OPS) | set(SHORT_BRANCHES) | set(LONG_BRANCHES)
               | set(SIMPLE_OPS) | {'OUT', 'INP', 'SKP', 'ORG', 'EQU', 'DB', 'DW', 'DS', 'END'})

TOKEN = re.compile(r'\s*(?:(\$[0-9A-Fa-f]+|0[xX][0-9A-Fa-f]+|\d+)|([A-Za-z_][A-Za-z0-9_]*)|(\'[^\']*\')|([(),+\-])|("([^"]*)"))')


class AsmError(Exception):
    pass


def strip_comment(line: str) -> str:
    out, in_string = [], False
    for ch in line:
        if ch == '"':
            in_string = not in_string
        if ch == ';' and not in_string:
            break
        out.append(ch)
    return ''.join(out)


def tokenize(expr: str):
    pos, tokens = 0, []
    while pos < len(expr):
        if expr[pos].isspace():
            pos += 1
            continue
        m = TOKEN.match(expr, pos)
        if not m:
            raise AsmError(f'cannot parse expression: {expr!r}')
        pos = m.end()
        tokens.append(m.group(0).strip())
    return tokens


def parse_expr(tokens, symbols, pc):
    def value(tok):
        if tok.startswith('$'):
            return int(tok[1:], 16)
        if tok.lower().startswith('0x'):
            return int(tok, 16)
        if tok.isdigit():
            return int(tok)
        if tok.startswith("'"):
            return ord(tok[1])
        if tok in symbols:
            return symbols[tok]
        raise AsmError(f'unknown symbol: {tok}')

    def primary(index):
        tok = tokens[index]
        if tok == '(':
            result, nxt = parse_add(index + 1)
            if nxt >= len(tokens) or tokens[nxt] != ')':
                raise AsmError('missing ")"')
            return result, nxt + 1
        if tok in ('HI', 'LO') and index + 1 < len(tokens) and tokens[index + 1] == '(':
            inner, nxt = parse_add(index + 2)
            if nxt >= len(tokens) or tokens[nxt] != ')':
                raise AsmError('missing ")"')
            return (inner >> 8 if tok == 'HI' else inner & 0xFF), nxt + 1
        return value(tok), index + 1

    def parse_add(index):
        result, index = primary(index)
        while index < len(tokens) and tokens[index] in '+-':
            rhs, index2 = primary(index + 1)
            result = result + rhs if tokens[index] == '+' else result - rhs
            index = index2
        return result, index

    result, end = parse_add(0)
    if end != len(tokens):
        raise AsmError(f'trailing tokens in expression: {" ".join(tokens)!r}')
    return result & 0xFFFF


def instruction_size(mnemonic: str, operand: str, symbols: dict[str, int], pc: int) -> int:
    if mnemonic in REG_OPS or mnemonic in SIMPLE_OPS:
        return 1
    if mnemonic in IMM_OPS:
        return 2
    if mnemonic in SHORT_BRANCHES:
        return 2
    if mnemonic in LONG_BRANCHES:
        return 3
    if mnemonic == 'OUT' or mnemonic == 'INP':
        return 1
    if mnemonic == 'SKP':
        return 1
    if mnemonic in ('DB',):
        return db_size(operand)
    if mnemonic == 'DW':
        return dw_size(operand)
    if mnemonic == 'DS':
        return parse_expr(tokenize(operand), symbols, pc)
    raise AsmError(f'unknown mnemonic: {mnemonic}')


def db_size(operand: str) -> int:
    size = 0
    for part in split_db(operand):
        if part.startswith('"'):
            size += len(part) - 2
        else:
            size += 1
    return size


def dw_size(operand: str) -> int:
    return 2 * len(split_db(operand))


def split_db(operand: str):
    parts, current, in_string = [], [], False
    for ch in operand:
        if ch == '"':
            in_string = not in_string
            current.append(ch)
        elif ch == ',' and not in_string:
            parts.append(''.join(current).strip())
            current = []
        else:
            current.append(ch)
    if ''.join(current).strip():
        parts.append(''.join(current).strip())
    return parts


def parse_line(line: str):
    """Returns (label, mnemonic, operand)."""
    line = strip_comment(line).strip()
    label = None
    if not line:
        return None, None, None
    m = re.match(r'^([A-Za-z_][A-Za-z0-9_]*):\s*(.*)$', line)
    if m:
        label, line = m.group(1), m.group(2).strip()
    if not line:
        return label, None, None
    m = re.match(r'^([A-Za-z_][A-Za-z0-9_]*)(?:\s+(.*))?$', line)
    mnemonic, operand = m.group(1).upper(), (m.group(2) or '').strip()
    # "TABLE DS 12" style: the first word names the line, the second is the directive.
    if mnemonic not in KNOWN_WORDS:
        first, _, rest = operand.partition(' ')
        if first.upper() in ('EQU', 'ORG', 'DB', 'DW', 'DS', 'END'):
            label = mnemonic
            mnemonic = first.upper()
            operand = rest.strip()
    return label, mnemonic, operand


def assemble(source: str, source_name: str = 'source'):
    symbols: dict[str, int] = {}
    statements: list[tuple] = []  # (line_no, label, mnemonic, operand)
    pc = 0

    for line_no, raw in enumerate(source.splitlines(), start=1):
        label, mnemonic, operand = parse_line(raw)
        if label is not None:
            if label in symbols:
                raise AsmError(f'{source_name}:{line_no}: duplicate label {label}')
            symbols[label] = pc
        if mnemonic is None:
            continue
        if mnemonic == 'ORG':
            pc = parse_expr(tokenize(operand), symbols, pc)
            statements.append((line_no, label, mnemonic, operand))
            continue
        if mnemonic == 'EQU' and label is not None:
            # "NAME EQU expr" or "NAME: EQU expr": the value replaces the pc the label got above.
            symbols[label] = parse_expr(tokenize(operand), symbols, pc)
            continue
        if mnemonic == 'END':
            break
        statements.append((line_no, label, mnemonic, operand))
        pc += instruction_size(mnemonic, operand, symbols, pc)

    output = bytearray()
    listing: list[str] = []
    pc = 0
    for line_no, label, mnemonic, operand in statements:
        start = pc
        if mnemonic == 'ORG':
            org = parse_expr(tokenize(operand), symbols, pc)
            if org < pc:
                raise AsmError(f'{source_name}:{line_no}: ORG ${org:04X} moves backwards')
            output.extend(bytes(org - pc))
            pc = org
            continue
        if mnemonic == 'DB':
            for part in split_db(operand):
                if part.startswith('"'):
                    text = part[1:-1]
                    output.extend(text.encode('ascii'))
                    pc += len(text)
                else:
                    output.append(parse_expr(tokenize(part), symbols, pc) & 0xFF)
                    pc += 1
        elif mnemonic == 'DW':
            for part in split_db(operand):
                value = parse_expr(tokenize(part), symbols, pc)
                output.extend([(value >> 8) & 0xFF, value & 0xFF])
                pc += 2
        elif mnemonic == 'DS':
            count = parse_expr(tokenize(operand), symbols, pc)
            output.extend(bytes(count))
            pc += count
        elif mnemonic in REG_OPS:
            reg = register_number(operand, source_name, line_no)
            output.append(REG_OPS[mnemonic][0] | reg)
            pc += 1
        elif mnemonic in SIMPLE_OPS:
            output.append(SIMPLE_OPS[mnemonic])
            pc += 1
        elif mnemonic in IMM_OPS:
            output.append(IMM_OPS[mnemonic])
            output.append(parse_expr(tokenize(operand), symbols, pc) & 0xFF)
            pc += 2
        elif mnemonic in SHORT_BRANCHES:
            target = parse_expr(tokenize(operand), symbols, pc)
            output.append(SHORT_BRANCHES[mnemonic])
            if (target & 0xFF00) != ((start + 2) & 0xFF00):
                raise AsmError(f'{source_name}:{line_no}: short branch to ${target:04X} leaves the page')
            output.append(target & 0xFF)
            pc += 2
        elif mnemonic in LONG_BRANCHES:
            target = parse_expr(tokenize(operand), symbols, pc)
            output.extend([LONG_BRANCHES[mnemonic], (target >> 8) & 0xFF, target & 0xFF])
            pc += 3
        elif mnemonic in ('OUT', 'INP'):
            port = parse_expr(tokenize(operand), symbols, pc)
            if not 1 <= port <= 7:
                raise AsmError(f'{source_name}:{line_no}: {mnemonic} port must be 1..7')
            output.append((0x60 if mnemonic == 'OUT' else 0x68) | port)
            pc += 1
        elif mnemonic == 'SKP':
            output.append(0x38)
            pc += 1
        else:
            raise AsmError(f'{source_name}:{line_no}: unhandled statement {mnemonic}')
        listing.append(f'{start:04X}: ' + ' '.join(f'{b:02X}' for b in output[start:pc]).ljust(12) +
                       (' ' + mnemonic if mnemonic else '') + (f' {operand}' if operand else ''))
    return bytes(output), '\n'.join(listing)


def register_number(operand: str, source_name: str, line_no: int) -> int:
    tokens = tokenize(operand)
    if len(tokens) != 1:
        raise AsmError(f'{source_name}:{line_no}: expected a single register R0..R15')
    token = tokens[0]
    if token.upper().startswith('R') and token[1:].isdigit():
        reg = int(token[1:])
    elif token.isdigit():
        reg = int(token)
    else:
        raise AsmError(f'{source_name}:{line_no}: expected a register R0..R15, got {token!r}')
    if not 0 <= reg <= 15:
        raise AsmError(f'{source_name}:{line_no}: register number must be 0..15')
    return reg


def main(argv=None):
    parser = argparse.ArgumentParser(description='CDP1802 two-pass assembler')
    parser.add_argument('source', help='assembly source file')
    parser.add_argument('-o', '--output', required=True, help='raw binary output')
    parser.add_argument('--listing', help='optional listing file')
    args = parser.parse_args(argv)

    try:
        data, listing = assemble(open(args.source, encoding='utf-8').read(), args.source)
    except (AsmError, OSError) as ex:
        print(f'asm1802: {ex}', file=sys.stderr)
        return 1
    with open(args.output, 'wb') as handle:
        handle.write(data)
    if args.listing:
        with open(args.listing, 'w', encoding='utf-8') as handle:
            handle.write(listing + '\n')
    print(f'{args.source}: {len(data)} bytes -> {args.output}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
